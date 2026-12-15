using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace TaskbarSelect
{
    // Only Key and Name are copied to an AppRule. A search hit is never a
    // launch request. Executables use the existing exe:path rule format.
    // The search query, aliases and shortcut arguments are never saved.
    internal sealed class ExclusionApp
    {
        internal readonly string Key, Name;
        internal bool Running, Excluded, DuplicateName;
        internal string Path;
        readonly List<string> aliases = new List<string>();

        internal ExclusionApp(string key, string name)
        {
            Key = key;
            Name = String.IsNullOrWhiteSpace(name) ? "Application" : name.Trim();
            AddName(Name);
        }

        internal void AddName(string value)
        {
            string name = GhostAppSearch.Normalize(value);
            if (name.Length > 0 && !aliases.Contains(name)) aliases.Add(name);
        }

        internal int Score(string query, string[] words)
        {
            int best = Int32.MaxValue;
            foreach (string alias in aliases) best = Math.Min(best, GhostAppSearch.Rank(alias, query, words));
            return best;
        }

        internal string Detail(bool searching)
        {
            string status = Running ? "Running" : "Not running";
            if (DuplicateName && Key.Length > 0) return status + "  ·  " + Identity;
            return searching || !Running ? status : "";
        }

        internal string Identity
        {
            get {
                if (Key.StartsWith("app:", StringComparison.OrdinalIgnoreCase)) return Key.Substring(4);
                if (!String.IsNullOrEmpty(Path)) return Path;
                return Key.StartsWith("exe:", StringComparison.OrdinalIgnoreCase) ? Key.Substring(4) : "";
            }
        }
    }

    internal sealed class AppExclusions
    {
        static readonly StringComparer Keys = StringComparer.OrdinalIgnoreCase;
        readonly List<ExclusionApp> apps;
        internal readonly int ExcludedCount;

        internal AppExclusions(IEnumerable<RunningApp> running, IEnumerable<GhostApp> installed, IEnumerable<AppRule> saved)
        {
            var index = new Dictionary<string, ExclusionApp>(Keys);
            // A live window is authoritative. A shortcut's display name may
            // differ from the executable description. Keep both searchable.
            foreach (var window in running) {
                if (String.IsNullOrWhiteSpace(window.Key)) continue;
                var app = Get(index, window.Key, window.Name);
                app.Running = true;
                app.Path = window.Path;
            }
            foreach (var rule in saved) {
                if (rule == null || String.IsNullOrWhiteSpace(rule.Key)) continue;
                var app = Get(index, rule.Key, rule.Name);
                if (String.IsNullOrEmpty(app.Path) && rule.Key.StartsWith("exe:", StringComparison.OrdinalIgnoreCase))
                    app.Path = rule.Key.Substring(4);
                if (!app.Excluded) ExcludedCount++;
                app.Excluded = true;
            }
            foreach (var shortcut in installed) {
                if (shortcut == null || String.IsNullOrWhiteSpace(shortcut.Name)) continue;
                string path = shortcut.TargetPath;
                if (!String.IsNullOrEmpty(path) && Keys.Equals(Path.GetFileName(path), "TaskbarSelect.exe")) continue;
                string key = GhostAppCatalog.ExclusionKey(shortcut);
                if (key.Length == 0) {
                    // A shared updater or an argument-based launcher cannot
                    // identify the process that owns the eventual window.
                    index["unresolved:" + shortcut.Id] = new ExclusionApp("", shortcut.Name);
                    continue;
                }
                var app = Get(index, key, shortcut.Name);
                if (String.IsNullOrEmpty(app.Path)) app.Path = path;
            }
            apps = index.Values.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(a => a.Key, Keys).ToList();
            for (int i = 0; i < apps.Count; ++i) {
                var app = apps[i];
                if (!String.IsNullOrEmpty(app.Path) && app.Path.IndexOfAny(Path.GetInvalidPathChars()) < 0)
                    app.AddName(Path.GetFileNameWithoutExtension(app.Path));
                if (i > 0 && Keys.Equals(app.Name, apps[i - 1].Name)) app.DuplicateName = apps[i - 1].DuplicateName = true;
            }
        }

        static ExclusionApp Get(Dictionary<string, ExclusionApp> index, string key, string name)
        {
            ExclusionApp app;
            if (!index.TryGetValue(key, out app)) index[key] = app = new ExclusionApp(key, name);
            else app.AddName(name);
            return app;
        }

        internal List<ExclusionApp> Find(string value)
        {
            if (String.IsNullOrWhiteSpace(value)) return apps.Where(a => a.Running || a.Excluded).ToList();
            string text = value.Trim();
            if (text.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) text = text.Substring(0, text.Length - 4);
            string query = GhostAppSearch.Normalize(text);
            if (query.Length == 0 || query.Length > 256) return new List<ExclusionApp>();
            var words = query.Split(' ');
            return apps.Select(app => new { App = app, Score = app.Score(query, words) })
                .Where(hit => hit.Score != Int32.MaxValue).OrderBy(hit => hit.Score).Select(hit => hit.App).ToList();
        }

        internal static void Set(List<AppRule> rules, ExclusionApp app, bool exclude)
        {
            if (String.IsNullOrWhiteSpace(app.Key)) return;
            if (!exclude) rules.RemoveAll(rule => Keys.Equals(rule.Key, app.Key));
            else if (!AppCatalog.Matches(rules, app.Key)) rules.Add(new AppRule { Key = app.Key, Name = app.Name });
        }
    }
}
