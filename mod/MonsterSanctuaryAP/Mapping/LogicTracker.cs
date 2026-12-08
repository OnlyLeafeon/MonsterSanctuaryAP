using System;
using System.Collections.Generic;
using System.Linq;
using MonsterSanctuaryAP.ArchipelagoClient;
using Newtonsoft.Json.Linq;

namespace MonsterSanctuaryAP.Mapping
{
    /// <summary>
    /// Tells the map tracker which locations are in logic. The world sends its
    /// region graph and rules in slot data "logic" (see world/logic_export.py);
    /// this reaches regions from the start over entrances whose rules hold with
    /// the items received so far, collects events (monsters met, champions,
    /// monuments...) in reached regions, and repeats until nothing changes.
    /// </summary>
    public static class LogicTracker
    {
        public enum Status { NoData, InLogic, Maybe, OutOfLogic }

        private delegate bool Rule(Func<string, int> count, Func<string, bool> reached, bool unknownHolds);

        private sealed class Spot
        {
            public string Region;
            public string Target;   // entrances
            public string Item;     // events
            public Rule Rule;
        }

        private static string _start;
        private static List<Spot> _entrances = new List<Spot>();
        private static List<Spot> _events = new List<Spot>();
        private static Dictionary<long, Spot> _locations = new Dictionary<long, Spot>();
        private static Dictionary<string, KeyValuePair<string, int>> _itemTokens = new Dictionary<string, KeyValuePair<string, int>>();
        // Obstacle token -> ways to clear it; each way is a list of (item, count) that must all be held.
        private static Dictionary<string, KeyValuePair<string, int>[][]> _obstacleTokens = new Dictionary<string, KeyValuePair<string, int>[][]>();
        private static HashSet<string> _reach = new HashSet<string>();
        private static bool _hasUnknown;

        private static int _evaluatedItems = -1;
        private static HashSet<long> _sure = new HashSet<long>();
        private static HashSet<long> _maybe = new HashSet<long>();

        public static bool HasData { get; private set; }

        public static void Load(object logic)
        {
            HasData = false;
            _evaluatedItems = -1;
            _entrances = new List<Spot>();
            _events = new List<Spot>();
            _locations = new Dictionary<long, Spot>();
            _itemTokens = new Dictionary<string, KeyValuePair<string, int>>();
            _obstacleTokens = new Dictionary<string, KeyValuePair<string, int>[][]>();
            _reach = new HashSet<string>();
            _hasUnknown = false;
            if (logic == null) return;
            try
            {
                JObject data = logic as JObject ?? JObject.FromObject(logic);
                _start = (string)data["start"] ?? "Menu";
                foreach (var token in (JObject)data["tokens"]["items"])
                    _itemTokens[token.Key] = new KeyValuePair<string, int>((string)token.Value[0], (int)token.Value[1]);
                // Version 1 listed item names (any one clears it); version 2 lists
                // ways, each [[item, count], ...] (Ability Lock adds unlock items).
                foreach (var token in (JObject)data["tokens"]["obstacles"])
                    _obstacleTokens[token.Key] = token.Value.Select(way => way.Type == JTokenType.String
                        ? new[] { new KeyValuePair<string, int>((string)way, 1) }
                        : way.Select(pair => new KeyValuePair<string, int>((string)pair[0], (int)pair[1])).ToArray()).ToArray();
                foreach (JArray row in data["entrances"])
                    _entrances.Add(new Spot { Region = (string)row[0], Target = (string)row[1], Rule = Clauses(row.Count > 2 ? row[2] : null) });
                foreach (JArray row in data["events"])
                    _events.Add(new Spot { Region = (string)row[0], Item = (string)row[1], Rule = Clauses(row[2]) });
                foreach (var row in (JObject)data["locations"])
                {
                    var values = (JArray)row.Value;
                    _locations[long.Parse(row.Key)] = new Spot { Region = (string)values[0], Rule = Clauses(values.Count > 1 ? values[1] : null) };
                }
                HasData = true;
                MonsterSanctuaryAPPlugin.Log.LogInfo($"[AP] Logic loaded: {_entrances.Count} entrances, {_locations.Count} locations, {_events.Count} events");
            }
            catch (Exception ex)
            {
                MonsterSanctuaryAPPlugin.Log.LogWarning($"[AP] Could not read the slot's logic; the map won't show what is in logic: {ex.Message}");
            }
        }

        /// <summary>True if a room (scene) or a part of it is reachable in logic; null without logic data.</summary>
        public static bool? IsRoomInLogic(string scene)
        {
            if (!HasData || string.IsNullOrEmpty(scene)) return null;
            Refresh();
            string prefix = scene + "_";
            return _reach.Any(r => r == scene || r.StartsWith(prefix));
        }

        public static Status Get(long locationId)
        {
            if (!HasData || !_locations.ContainsKey(locationId)) return Status.NoData;
            Refresh();
            if (_sure.Contains(locationId)) return Status.InLogic;
            return _maybe.Contains(locationId) ? Status.Maybe : Status.OutOfLogic;
        }

        // --- evaluation ------------------------------------------------------------

        private static void Refresh()
        {
            var received = ApState.Session?.Items?.AllItemsReceived;
            int count = received?.Count ?? 0;
            if (count == _evaluatedItems) return;
            _evaluatedItems = count;

            var have = new Dictionary<string, int>();
            if (received != null)
            {
                foreach (var item in received.ToArray())
                {
                    string name = item?.ItemName ?? ApState.Session.Items.GetItemName(item.ItemId);
                    if (name == null) continue;
                    have.TryGetValue(name, out int n);
                    have[name] = n + 1;
                }
            }
            _sure = Evaluate(have, false, _reach = new HashSet<string>());
            _maybe = _hasUnknown ? Evaluate(have, true) : _sure;
        }

        // Exposed for tests: locations in logic for a given item count.
        public static HashSet<long> Evaluate(Dictionary<string, int> received, bool unknownHolds, HashSet<string> reach = null)
        {
            var have = new Dictionary<string, int>(received);
            reach = reach ?? new HashSet<string>();
            reach.Clear();
            reach.Add(_start);
            var collected = new bool[_events.Count];
            Func<string, int> count = name => have.TryGetValue(name, out int n) ? n : 0;
            Func<string, bool> reached = reach.Contains;

            bool changed = true;
            while (changed)
            {
                changed = false;
                foreach (var entrance in _entrances)
                {
                    if (!reach.Contains(entrance.Region) || reach.Contains(entrance.Target)) continue;
                    if (!entrance.Rule(count, reached, unknownHolds)) continue;
                    reach.Add(entrance.Target);
                    changed = true;
                }
                for (int i = 0; i < _events.Count; i++)
                {
                    var e = _events[i];
                    if (collected[i] || !reach.Contains(e.Region) || !e.Rule(count, reached, unknownHolds)) continue;
                    collected[i] = true;
                    have[e.Item] = count(e.Item) + 1;
                    changed = true;
                }
            }

            var result = new HashSet<long>();
            foreach (var location in _locations)
                if (reach.Contains(location.Value.Region) && location.Value.Rule(count, reached, unknownHolds))
                    result.Add(location.Key);
            return result;
        }

        // --- rules -----------------------------------------------------------------

        private static Rule Clauses(JToken clauses)
        {
            var rules = new List<Rule>();
            if (clauses != null)
                foreach (JToken clause in clauses)
                    rules.Add(Clause(clause));
            if (rules.Count == 0) return (c, r, u) => true;
            return (c, r, u) => rules.All(rule => rule(c, r, u));
        }

        private static Rule Clause(JToken clause)
        {
            if (clause.Type == JTokenType.String) return Expression((string)clause);
            var obj = (JObject)clause;
            if (obj["has"] != null)
            {
                string item = (string)obj["has"];
                int n = obj["n"] != null ? (int)obj["n"] : 1;
                return (c, r, u) => c(item) >= n;
            }
            if (obj["reach"] != null)
            {
                string[] regions = obj["reach"].Select(t => (string)t).ToArray();
                return (c, r, u) => regions.Any(r);
            }
            if (obj["reach_all"] != null)
            {
                string[] regions = obj["reach_all"].Select(t => (string)t).ToArray();
                return (c, r, u) => regions.All(r);
            }
            _hasUnknown = true;
            return (c, r, u) => u;
        }

        // "DJ | BW & (S | !M)": ! binds tightest, then &, then |.
        private static Rule Expression(string text)
        {
            var tokens = new List<string>();
            for (int i = 0; i < text.Length;)
            {
                char ch = text[i];
                if (char.IsWhiteSpace(ch)) { i++; continue; }
                if ("&|!()".IndexOf(ch) >= 0) { tokens.Add(ch.ToString()); i++; continue; }
                int start = i;
                while (i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] == '_')) i++;
                if (i == start) throw new FormatException($"bad character '{ch}' in logic '{text}'");
                tokens.Add(text.Substring(start, i - start));
            }
            int pos = 0;
            Rule result = ParseOr(tokens, ref pos);
            if (pos != tokens.Count) throw new FormatException($"unexpected '{tokens[pos]}' in logic '{text}'");
            return result;
        }

        private static Rule ParseOr(List<string> t, ref int pos)
        {
            var parts = new List<Rule> { ParseAnd(t, ref pos) };
            while (pos < t.Count && t[pos] == "|") { pos++; parts.Add(ParseAnd(t, ref pos)); }
            return parts.Count == 1 ? parts[0] : (c, r, u) => parts.Any(p => p(c, r, u));
        }

        private static Rule ParseAnd(List<string> t, ref int pos)
        {
            var parts = new List<Rule> { ParseNot(t, ref pos) };
            while (pos < t.Count && t[pos] == "&") { pos++; parts.Add(ParseNot(t, ref pos)); }
            return parts.Count == 1 ? parts[0] : (c, r, u) => parts.All(p => p(c, r, u));
        }

        private static Rule ParseNot(List<string> t, ref int pos)
        {
            if (pos >= t.Count) throw new FormatException("logic ends early");
            if (t[pos] == "!") { pos++; Rule inner = ParseNot(t, ref pos); return (c, r, u) => !inner(c, r, u); }
            if (t[pos] == "(")
            {
                pos++;
                Rule inner = ParseOr(t, ref pos);
                if (pos >= t.Count || t[pos] != ")") throw new FormatException("missing ')' in logic");
                pos++;
                return inner;
            }
            return Token(t[pos++]);
        }

        private static Rule Token(string token)
        {
            if (_itemTokens.TryGetValue(token, out var item))
                return (c, r, u) => c(item.Key) >= item.Value;
            if (_obstacleTokens.TryGetValue(token, out var ways))
                return (c, r, u) => ways.Any(way => way.All(need => c(need.Key) >= need.Value));
            MonsterSanctuaryAPPlugin.Log.LogWarning($"[AP] Unknown logic token '{token}'");
            return (c, r, u) => false;
        }
    }
}
