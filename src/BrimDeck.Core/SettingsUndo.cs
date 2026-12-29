using System.Text.Json;
using System.Text.Json.Nodes;

namespace BrimDeck.Core;

// Takes back one change of the settings: every member it changed, those that came along with it included, goes back to what it was,
// except where something else has changed it since.
public static class SettingsUndo
{
    // was and after: the settings before and after that change; now: as they stand. ruled: whether a rule turns pass-through on now; what
    // one turned on then is not the user's, and does not come back without it.
    // Another profile may be in use by now: each profile's part is taken back in that profile, or left out once the profile is gone.
    public static DeckSettings TakeBack(DeckSettings now, DeckSettings was, DeckSettings after, bool ruled)
    {
        bool kept = Profiles.Find(now, was.CurrentProfile) is not null;
        JsonObject Changed(DeckSettings settings)
        {
            var all = Written(settings);
            if (!ruled && settings.ClickThroughByRule) { all[nameof(DeckSettings.ClickThrough)] = false; all[nameof(DeckSettings.ClickThroughByRule)] = false; }
            if (!kept) foreach (var key in all.Select(pair => pair.Key).Where(Profiles.IsProfileKey).ToList()) all.Remove(key);
            return all;
        }
        var back = Written(kept ? Profiles.Switch(now, was.CurrentProfile) : now); Merge(back, Changed(was), Changed(after));
        var settings = back.Deserialize<DeckSettings>() ?? new(); settings.Normalize();
        return Profiles.Switch(settings, now.CurrentProfile);
    }
    // Takes back a change of the columns or accounts. Where as many columns show by now as a profile can, one that was removed comes back
    // hidden rather than in place of one shown since.
    public static DeckSettings BringBack(DeckSettings now, DeckSettings was, DeckSettings after, bool ruled)
    {
        if (Profiles.Find(now, was.CurrentProfile) is not null && Profiles.For(now, was.CurrentProfile) is { ColumnsFull: true } full)
        { was = was.Copy(); foreach (var column in was.UsageColumns.Where(column => full.Column(column.Id) is null)) column.Enabled = false; }
        // The key of an account that was added is saved a moment later (SaveQueue.KeepKey), which is still part of adding it.
        after = after.Copy();
        foreach (var added in after.Apps.Where(app => was.Entry(app.InstanceId) is null)) if (now.Entry(added.InstanceId) is { } app) (added.SecretRevision, added.AccountUser) = (app.SecretRevision, app.AccountUser);
        return TakeBack(now, was, after, ruled);
    }
    private static JsonObject Written(DeckSettings settings) => JsonSerializer.SerializeToNode(settings)!.AsObject();

    private static void Merge(JsonObject now, JsonObject was, JsonObject after)
    {
        foreach (var key in was.Select(pair => pair.Key).Union(after.Select(pair => pair.Key)).ToList())
        {
            JsonNode? before = was[key], changed = after[key], present = now[key];
            if (JsonNode.DeepEquals(before, changed)) continue;
            if (JsonNode.DeepEquals(present, changed)) { if (was.ContainsKey(key)) now[key] = before?.DeepClone(); else now.Remove(key); }
            else if (present is JsonObject one && before is JsonObject two && changed is JsonObject three) Merge(one, two, three);
            else if (present is JsonArray list && before is JsonArray old && changed is JsonArray next) MergeItems(list, old, next);
        }
    }
    // A list changed since as well: only of things with an id of their own can it be told which are which. One that comes back stands
    // after the one it stood after, or the nearest before it that is still there.
    private static void MergeItems(JsonArray now, JsonArray was, JsonArray after)
    {
        if (Named(now) is not { } present || Named(was) is not { } before || Named(after) is not { } changed) return;
        int place = 0;
        foreach (var (id, old) in before)
        {
            bool there = present.TryGetValue(id, out var item);
            if (changed.TryGetValue(id, out var next)) { if (there) Merge(item!, old, next); }
            else if (!there) { now.Insert(place++, old.DeepClone()); continue; }
            if (there) place = now.IndexOf(item) + 1;
        }
        foreach (var (id, added) in changed)
            if (!before.ContainsKey(id) && present.TryGetValue(id, out var item) && JsonNode.DeepEquals(item, added)) now.Remove(item);
    }
    private static Dictionary<string, JsonObject>? Named(JsonArray list)
    {
        var named = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        foreach (var node in list)
            if (node is not JsonObject item || (item["InstanceId"] ?? item["Id"] ?? item["Key"])?.ToJsonString() is not { } id || !named.TryAdd(id, item)) return null;
        return named;
    }
}
