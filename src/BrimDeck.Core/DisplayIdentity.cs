using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace BrimDeck.Core;

public static class DisplayIdentity
{
    // Only the manufacturer, product and serial identify the panel. Timings and extension blocks can change with the port.
    // Keep a digest in settings and exports, never the serial itself.
    public static string? FromEdid(ReadOnlySpan<byte> edid)
    {
        ReadOnlySpan<byte> header = [0, 255, 255, 255, 255, 255, 255, 0];
        if (edid.Length < 128 || !edid.StartsWith(header)) return null;
        int sum = 0;
        foreach (byte b in edid[..128]) sum += b;
        if (sum % 256 != 0) return null;

        // Some panels report only the numeric serial, others only a serial descriptor.
        uint number = BinaryPrimitives.ReadUInt32LittleEndian(edid[12..]);
        if (number is 1 or 0x01010101 or uint.MaxValue) number = 0;
        string serial = "";
        ReadOnlySpan<byte> serialTag = [0, 0, 0, 255, 0];
        for (int offset = 54; offset < 126; offset += 18)
        {
            var descriptor = edid.Slice(offset, 18);
            if (!descriptor.StartsWith(serialTag)) continue;
            var text = descriptor[5..];
            if (!Ascii.IsValid(text)) continue;
            serial = Encoding.ASCII.GetString(text).Trim(' ', '\0', '\n', '\r').ToUpperInvariant();
            if (serial is "N/A" or "UNKNOWN" or "123456789" || !serial.Any(char.IsAsciiLetterOrDigit)
                || serial.All(c => c == '0') || serial.Any(char.IsControl)) serial = "";
            break;
        }
        if (number == 0 && serial.Length == 0) return null;
        return Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes($"{Convert.ToHexString(edid[8..12])}:{number:X8}:{serial}")));
    }

    // Resolve the paths before either the settings page or a panel uses them. Windows usually keeps the old device's
    // EDID after a port change, so a choice saved before HardwareKey existed can also follow the monitor.
    public static bool Restore(DeckSettings settings, IReadOnlyList<(string Id, string Name)> connected, Func<string, string?> read)
    {
        if (connected.Count == 0 || settings.DisplayMonitors.Count == 0 && settings.ProfileRules.All(r => r.Displays.Count == 0)) return false;
        var keys = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        string? Key(string id) => keys.TryGetValue(id, out var key) ? key : keys[id] = read(id);
        var here = connected.DistinctBy(d => d.Id, StringComparer.OrdinalIgnoreCase).ToDictionary(d => d.Id, StringComparer.OrdinalIgnoreCase);
        var unique = here.Values.Where(d => Key(d.Id) != null).GroupBy(d => Key(d.Id)!)
            .Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.Single());
        bool changed = false;

        // Each rule and the normal selection are independent. A path match always wins. A hardware match must
        // be unambiguous on both sides, including displays that already have a path match.
        void RestoreList<T>(List<T> list, Func<T, string> id, Func<T, string?> hardware,
            Func<T, string, string, string?, T> bind, Func<T, T, bool> sameChoice)
        {
            if (list.Count == 0) return;
            string? Saved(T item) => here.ContainsKey(id(item)) ? Key(id(item)) ?? hardware(item) : hardware(item) ?? Key(id(item));
            var groups = list.ToLookup(Saved);
            for (int i = list.Count - 1; i >= 0; i--)
            {
                var item = list[i];
                string path = id(item);
                string? key = Saved(item);
                if (!here.TryGetValue(path, out var target))
                {
                    if (key == null || !unique.TryGetValue(key, out target)) continue;
                    var aliases = groups[key];
                    if (aliases.Count() != 1)
                    {
                        // A user may already have reselected this monitor on its new port. Keep the exact choice
                        // once, so turning it off later cannot bring the old identical entry back.
                        if (aliases.Any(other => id(other).Equals(target.Id, StringComparison.OrdinalIgnoreCase) && sameChoice(item, other)))
                        {
                            list.RemoveAt(i);
                            changed = true;
                        }
                        continue;
                    }
                }
                if (path == target.Id && key == hardware(item)) continue;
                list[i] = bind(item, target.Id, target.Name, key);
                changed = true;
            }
        }

        RestoreList(settings.DisplayMonitors, d => d.Id, d => d.HardwareKey,
            (d, id, name, key) => d with { Id = id, Name = name, HardwareKey = key }, (a, b) => a.Profile == b.Profile);
        foreach (var rule in settings.ProfileRules)
            RestoreList(rule.Displays, d => d.Id, d => d.HardwareKey,
                (d, id, name, key) => new ProfileRuleDisplay { Id = id, Name = name, HardwareKey = key, Profile = d.Profile, Hidden = d.Hidden },
                (a, b) => a.Profile == b.Profile && a.Hidden == b.Hidden);
        return changed;
    }
}
