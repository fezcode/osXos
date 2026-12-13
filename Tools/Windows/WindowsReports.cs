using System.Diagnostics;
using System.Net;
using System.Text.RegularExpressions;

namespace OsXos.Tools.Windows;

/// <summary>
/// Turns the four Windows diagnostics into reports that lead with what was found.
///
/// Every parser reads structure — columns, indentation, addresses — and never a
/// word of the utility's wording, because that wording is in the system's language.
/// One that does not recognise the shape returns null, and the caller falls back to
/// showing the output as it came.
/// </summary>
public static class WindowsReports
{
    // ---- driverquery /fo csv /v ----

    public static Report? Drivers(string csv)
    {
        var rows = Lines(csv).Select(Csv).Where(r => r.Count >= 14).ToList();
        if (rows.Count < 2) return null;

        // Row 0 is the heading, in the system's language. Columns are positional.
        var drivers = rows.Skip(1).Select(r => new
        {
            Module = r[0].Trim(),
            // "@%SystemRoot%\System32\drivers\tcpipreg.sys,-10110" is a name Windows
            // never resolved; the module name says more.
            Name = r[1].TrimStart().StartsWith('@') ? r[0].Trim() : r[1].Trim(' ', '_'),
            Type = r[3].Trim(),
            Start = r[4].Trim(),
            State = r[5].Trim(),
            Path = r[13].Trim(),
        }).ToList();

        var groups = drivers.GroupBy(d => d.State)
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase).ToList();

        var items = new List<PreviewItem>();
        foreach (var group in groups)
        {
            items.Add(PreviewItem.Heading($"{group.Key} · {group.Count():N0}"));
            foreach (var d in group.OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase))
                items.Add(new PreviewItem(
                    d.Name.Length > 0 ? d.Name : d.Module,
                    string.Join(" · ", new[] { d.Module, d.Type, d.Start, d.Path }.Where(s => s.Length > 0))));
        }

        var counts = string.Join(", ", groups.Select(g => $"{g.Count():N0} {g.Key.ToLowerInvariant()}"));
        return new Report(items,
            $"{drivers.Count:N0} drivers: {counts}. Filter by a name, a .sys file or a start mode to find one.");
    }

    static List<string> Csv(string line)
    {
        var fields = new List<string>();
        var field = new System.Text.StringBuilder();
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < line.Length && line[i + 1] == '"') { field.Append('"'); i++; }
                else if (c == '"') quoted = false;
                else field.Append(c);
            }
            else if (c == '"') quoted = true;
            else if (c == ',') { fields.Add(field.ToString()); field.Clear(); }
            else field.Append(c);
        }
        fields.Add(field.ToString());
        return fields;
    }

    // ---- netstat -a -n -o ----

    static readonly Regex Connection = new(
        @"^\s*(?<proto>TCP|UDP)\s+(?<local>\S+)\s+(?<remote>\S+)\s+(?:(?<state>\S+)\s+)?(?<pid>\d+)\s*$",
        RegexOptions.Compiled);

    sealed record Socket(string Proto, string LocalHost, string LocalPort, string Remote, string State, int Pid);

    public static Report? Connections(string text, Func<int, string?>? processName = null)
    {
        processName ??= ProcessName;
        var sockets = new List<Socket>();
        foreach (var line in Lines(text))
        {
            var m = Connection.Match(line);
            if (!m.Success) continue;
            var (host, port) = Split(m.Groups["local"].Value);
            sockets.Add(new Socket(m.Groups["proto"].Value, host, port, m.Groups["remote"].Value,
                m.Groups["state"].Value, int.Parse(m.Groups["pid"].Value)));
        }
        if (sockets.Count == 0) return null;

        var names = new Dictionary<int, string>();
        string Name(int pid) => names.TryGetValue(pid, out var n) ? n
            : names[pid] = processName(pid) is { Length: > 0 } found ? found : $"Process {pid}";

        // A socket with no far end is waiting for traffic. That holds in every
        // language, where the LISTENING column does not.
        static bool Waiting(Socket s) => s.Remote is "*:*" || s.Remote.EndsWith(":0", StringComparison.Ordinal);

        var listening = sockets.Where(Waiting)
            .GroupBy(s => (s.Proto, s.LocalPort, s.Pid))
            .Select(g => new
            {
                g.Key.Proto, g.Key.LocalPort, g.Key.Pid,
                Hosts = g.Select(s => s.LocalHost).Distinct().ToList(),
            })
            .OrderBy(l => Name(l.Pid), StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(l => int.TryParse(l.LocalPort, out var p) ? p : 0)
            .ToList();

        var network = listening.Where(l => !l.Hosts.All(Loopback)).ToList();
        var local = listening.Where(l => l.Hosts.All(Loopback)).ToList();
        var open = sockets.Where(s => !Waiting(s))
            .OrderBy(s => Name(s.Pid), StringComparer.CurrentCultureIgnoreCase).ThenBy(s => s.Remote).ToList();

        var items = new List<PreviewItem>();
        void Listening(string title, int count)
        {
            if (count > 0) items.Add(PreviewItem.Heading($"{title} · {count:N0}"));
        }

        Listening("Listening for the network", network.Count);
        foreach (var l in network)
            items.Add(new PreviewItem(Name(l.Pid), $"PID {l.Pid} · on {string.Join(", ", l.Hosts)}")
                { Value = $"{l.Proto} {l.LocalPort}" });

        Listening("Listening for this PC only", local.Count);
        foreach (var l in local)
            items.Add(new PreviewItem(Name(l.Pid), $"PID {l.Pid} · on {string.Join(", ", l.Hosts)}")
                { Value = $"{l.Proto} {l.LocalPort}" });

        if (open.Count > 0) items.Add(PreviewItem.Heading($"Open connections · {open.Count:N0}"));
        foreach (var s in open)
            items.Add(new PreviewItem(Name(s.Pid),
                $"PID {s.Pid} · {s.Proto} from {s.LocalHost}:{s.LocalPort}{(s.State.Length > 0 ? " · " + s.State : "")}")
                { Value = s.Remote });

        var programs = network.Select(l => l.Pid).Distinct().Count();
        return new Report(items,
            $"{network.Count:N0} port{(network.Count == 1 ? "" : "s")} listening for the network from {programs:N0} program{(programs == 1 ? "" : "s")}, " +
            $"{local.Count:N0} for this PC only, {open.Count:N0} open connection{(open.Count == 1 ? "" : "s")}. " +
            "A listening port can still be closed off by the firewall.");
    }

    static (string Host, string Port) Split(string endpoint)
    {
        var colon = endpoint.LastIndexOf(':');
        return colon < 0 ? (endpoint, "") : (endpoint[..colon], endpoint[(colon + 1)..]);
    }

    static bool Loopback(string host)
    {
        var bare = host.Trim('[', ']');
        var zone = bare.IndexOf('%');
        if (zone >= 0) bare = bare[..zone];
        return IPAddress.TryParse(bare, out var ip) && IPAddress.IsLoopback(ip);
    }

    static string? ProcessName(int pid)
    {
        if (pid == 0) return "System Idle Process";
        if (pid == 4) return "System";
        try
        {
            using var p = Process.GetProcessById(pid);
            return p.ProcessName;
        }
        catch
        {
            return null; // Gone since the snapshot, or not ours to look at.
        }
    }

    // ---- powercfg /availablesleepstates ----

    public static Report? SleepStates(string text)
    {
        var items = new List<PreviewItem>();
        var sections = new List<(string Title, List<string> States)>();
        var stateIndent = -1;
        var last = -1;

        foreach (var line in Lines(text))
        {
            var indent = line.Length - line.TrimStart().Length;
            var body = line.Trim();

            if (indent == 0)
            {
                items.Add(PreviewItem.Heading(body.TrimEnd(':', ' ')));
                sections.Add((body, new List<string>()));
                stateIndent = -1;
                last = -1;
                continue;
            }
            if (sections.Count == 0) return null;

            // The first indented line under a heading sets the level a state sits
            // at; anything deeper, or behind a tab, is Windows' reason for it.
            var reason = line[0] == '\t' || (stateIndent >= 0 && indent > stateIndent);
            if (reason && last >= 0)
            {
                var state = items[last];
                items[last] = state with { Detail = state.Detail is null ? body : $"{state.Detail} {body}" };
                continue;
            }

            if (stateIndent < 0) stateIndent = indent;
            items.Add(new PreviewItem(body));
            last = items.Count - 1;
            sections[^1].States.Add(body);
        }

        if (sections.All(s => s.States.Count == 0)) return null;

        // Windows' own sentence and the names under it, so the first line is the
        // answer in whatever language the system speaks.
        var first = sections.First(s => s.States.Count > 0);
        return new Report(items, $"{first.Title.TrimEnd(':', ' ')}: {string.Join(", ", first.States)}.");
    }

    // ---- ipconfig /all ----

    static readonly Regex KeyValue = new(
        @"^(?<indent>\s+)(?<key>[^:]*?[^\s.:])[\s.]*:(?:\s(?<value>.*))?$", RegexOptions.Compiled);

    sealed class Adapter
    {
        public required string Title { get; init; }
        public List<(string Key, string Value)> Facts { get; } = new();
        public string? Address { get; set; }
    }

    public static Report? NetworkConfiguration(string text)
    {
        var adapters = new List<Adapter>();
        var keyIndent = -1;

        foreach (var line in Lines(text))
        {
            var indent = line.Length - line.TrimStart().Length;
            if (indent == 0)
            {
                adapters.Add(new Adapter { Title = line.Trim().TrimEnd(':', ' ') });
                keyIndent = -1;
                continue;
            }
            if (adapters.Count == 0) return null;
            var facts = adapters[^1].Facts;

            // A second DNS server sits alone on its own line, far to the right.
            var continuation = keyIndent >= 0 && indent > keyIndent + 6 && facts.Count > 0;
            var m = continuation ? Match.Empty : KeyValue.Match(line);
            if (m.Success)
            {
                keyIndent = indent;
                facts.Add((m.Groups["key"].Value.Trim(), m.Groups["value"].Value.Trim()));
            }
            else if (facts.Count > 0)
            {
                var (key, value) = facts[^1];
                facts[^1] = (key, value.Length == 0 ? line.Trim() : $"{value}, {line.Trim()}");
            }
        }

        if (adapters.Sum(a => a.Facts.Count) == 0) return null;

        // The first IPv4 value an adapter lists is its own address; the mask,
        // gateway and DNS servers all come after it. One without any is not
        // connected.
        foreach (var adapter in adapters.Skip(1))
            adapter.Address = adapter.Facts
                .Select(f => f.Value.Split('(', ' ', ',')[0])
                .FirstOrDefault(v => v.Count(c => c == '.') == 3 && IPAddress.TryParse(v, out _));

        var host = adapters[0];
        var connected = adapters.Skip(1).Where(a => a.Address is not null).ToList();
        var idle = adapters.Skip(1).Where(a => a.Address is null).ToList();

        var items = new List<PreviewItem>();
        void Add(Adapter a, string title)
        {
            var facts = a.Facts.Where(f => f.Value.Length > 0).ToList();
            if (facts.Count == 0) return;
            items.Add(PreviewItem.Heading(title));
            items.AddRange(facts.Select(f => PreviewItem.Fact(f.Key, f.Value)));
        }

        foreach (var a in connected) Add(a, $"{a.Title} · {a.Address}");
        Add(host, host.Title);
        foreach (var a in idle) Add(a, a.Title);

        var total = adapters.Count - 1;
        var summary = connected.Count == 0
            ? $"None of the {total:N0} adapters has an IPv4 address."
            : $"{connected.Count:N0} of {total:N0} adapters {(connected.Count == 1 ? "has" : "have")} an address: " +
              string.Join(", ", connected.Select(a => $"{a.Title} ({a.Address})")) + ". Adapters without one are listed last.";
        return new Report(items, summary);
    }

    static IEnumerable<string> Lines(string text) =>
        text.Replace("\r\n", "\n").Split('\n').Where(l => !string.IsNullOrWhiteSpace(l)).Select(l => l.TrimEnd());
}
