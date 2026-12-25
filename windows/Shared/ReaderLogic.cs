using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace EchoLen.Logic
{
    internal sealed class PendingNavigation
    {
        readonly Queue<Action> commands = new Queue<Action>();
        public void Enqueue(Action run) => commands.Enqueue(run);
        public int Count => commands.Count;
        public void Clear() => commands.Clear();
        public void Resume(Func<bool> busy)
        {
            while (commands.Count > 0 && !busy()) commands.Dequeue()();
        }
    }

    public static class KeyboardPolicy
    {
        public static bool Capture(int key, bool modified, bool ownWindow, bool navigating, bool hover, bool voiceEnabled = false, int inputKey = 0x74)
        {
            if (modified) return false;
            if (key >= 0x75 && key <= 0x79) return true;
            if (key == 0x1b) return hover || navigating || voiceEnabled;
            if (ownWindow) return false;
            return navigating && (key >= 0x25 && key <= 0x28 || key == 0x0d || (InputShortcut.Normalize(inputKey) != -1 && key == InputShortcut.Normalize(inputKey)));
        }
    }

    public static class InputShortcut
    {
        // Zero is the default for settings saved before this shortcut existed.
        public static readonly int[] Keys = { 0x74, 0x71, 0x72, 0x73, 0x7a, 0x7b, -1 };
        public static int Normalize(int key) => key == 0 || !Keys.Contains(key) ? 0x74 : key;
        public static string Label(int key) => Normalize(key) == -1 ? "Disabled" : "F" + (Normalize(key) - 0x6f);
    }

    public sealed class WindowPositions
    {
        readonly Dictionary<IntPtr, Target> saved = new Dictionary<IntPtr, Target>();
        public void Remember(IntPtr window, Target target)
        {
            if (window == IntPtr.Zero || target == null) return;
            saved[window] = target;
            if (saved.Count > 32) saved.Remove(saved.Keys.First(k => k != window));
        }
        public bool Has(IntPtr window) => saved.ContainsKey(window);
        public void Forget(IntPtr window) => saved.Remove(window);
        public void Clear() => saved.Clear();
        public Target Restore(IntPtr window, IEnumerable<Target> items)
        {
            if (!saved.TryGetValue(window, out var old)) return null;
            var match = items.FirstOrDefault(t => t.Id == old.Id && t.OriginalName == old.OriginalName && t.Text == old.Text);
            if (match == null) Forget(window);
            return match;
        }
    }

    public static class VoiceCommands
    {
        public static readonly string[] Commands = {
            "start", "next", "previous", "left", "right", "open", "repeat", "stop", "pause", "settings", "voice off", "help"
        };
        public static IEnumerable<string> Phrases => new[] { "echo len", "echolen", "echo lens" }
            .SelectMany(prefix => Commands.Select(command => prefix + " " + command));
        public static string Parse(string text, float confidence, bool outputActive, bool settling)
        {
            if (confidence < .75f) return null;
            var normalized = Regex.Replace((text ?? "").ToLowerInvariant(), @"\s+", " ").Trim();
            string command = null;
            foreach (var prefix in new[] { "echo len ", "echolen ", "echo lens " })
                if (normalized.StartsWith(prefix, StringComparison.Ordinal)) { command = normalized.Substring(prefix.Length); break; }
            if (command == null || !Commands.Contains(command)) return null;
            // While the app speaks, only stop is allowed. Read-aloud content cannot open controls.
            if ((outputActive || settling) && command != "stop") return null;
            return command;
        }
    }

    public sealed class Target
    {
        public string Id, Text, OriginalName;
        public double X, Y, Width, Height;
        public bool Actionable, NeedsOcr, Editable;
        public double Right => X + Width;
        public double Bottom => Y + Height;
        public double Cx => X + Width / 2;
        public double Cy => Y + Height / 2;
    }

    public static class Navigation
    {
        public static Target Next(IReadOnlyList<Target> items, Target origin, string direction)
        {
            if (items.Count == 0) return null;
            if (origin == null) return items.OrderBy(t => t.Y).ThenBy(t => t.X).First();
            bool vertical = direction == "Up" || direction == "Down";
            bool forward = direction == "Down" || direction == "Right";
            var candidates = items.Where(t => t.Id != origin.Id).Select(t => new
            {
                Item = t,
                Along = (vertical ? t.Cy - origin.Cy : t.Cx - origin.Cx) * (forward ? 1 : -1),
                Across = Math.Abs(vertical ? t.Cx - origin.Cx : t.Cy - origin.Cy),
                Overlap = vertical
                    ? Math.Min(t.Right, origin.Right) - Math.Max(t.X, origin.X)
                    : Math.Min(t.Bottom, origin.Bottom) - Math.Max(t.Y, origin.Y),
                Gap = vertical
                    ? Math.Max(0, Math.Max(t.X - origin.Right, origin.X - t.Right))
                    : Math.Max(0, Math.Max(t.Y - origin.Bottom, origin.Y - t.Bottom))
            }).Where(t => t.Along > 2).ToList();
            // Stay in the same column/row when one exists; offsets never require exact alignment.
            var beam = candidates.Where(t => t.Overlap > 1).ToList();
            var pool = beam.Count > 0 ? beam : candidates;
            return pool.OrderBy(t => t.Along + t.Gap * 2 + t.Across * .12)
                .ThenBy(t => t.Across).Select(t => t.Item).FirstOrDefault();
        }

        public static Target NextEditable(IReadOnlyList<Target> items, Target origin)
        {
            return items.Where(t => t.Editable && t.Id != origin?.Id &&
                (origin == null || t.Y > origin.Y + 3 || (Math.Abs(t.Y - origin.Y) <= 3 && t.X > origin.X + 3)))
                .OrderBy(t => t.Y).ThenBy(t => t.X).FirstOrDefault();
        }

        public static string EnglishText(string text, bool englishOnly)
        {
            var result = Regex.Replace(text ?? "", @"\s+", " ").Trim();
            if (englishOnly)
                result = Regex.Replace(result, @"[\u2e80-\u9fff\uac00-\ud7af\uf900-\ufaff\u3040-\u30ff]+", " ");
            result = Regex.Replace(result, @"\s+", " ").Trim();
            return result.Any(char.IsLetterOrDigit) ? result : "";
        }
    }

    // Only successful completion creates a heard entry. Cancellation never does.
    public sealed class ReadingHistory
    {
        readonly HashSet<string> completed = new HashSet<string>();
        readonly Queue<string> order = new Queue<string>();
        long sequence;
        long pending;
        string pendingKey;
        public long Begin(string key, bool repeat = false)
        {
            if (!repeat && (completed.Contains(key) || pendingKey == key)) return 0;
            pendingKey = key;
            return pending = ++sequence;
        }
        public void Finish(long ticket, bool success)
        {
            if (ticket != pending || ticket == 0) return;
            if (success && completed.Add(pendingKey))
            {
                order.Enqueue(pendingKey);
                while (order.Count > 1500) completed.Remove(order.Dequeue());
            }
            pending = 0; pendingKey = null;
        }
        public void Cancel() { pending = 0; pendingKey = null; }
        public void Clear() { Cancel(); completed.Clear(); order.Clear(); }
    }
}
