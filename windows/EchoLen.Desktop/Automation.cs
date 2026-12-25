using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Text;
using EchoLen.Logic;

namespace EchoLen.Desktop
{
    internal sealed class Activation
    {
        public bool Success, Typing;
        public string Message;
    }
    internal sealed class Automation : IDisposable
    {
        readonly BlockingCollection<Action> requests = new BlockingCollection<Action>(1);
        readonly Dictionary<string, AutomationElement> elements = new Dictionary<string, AutomationElement>();
        public volatile bool ReadAssetNames, RecognizePixels;
        internal static bool IsAssetName(string value) => System.Text.RegularExpressions.Regex.IsMatch((value ?? "").Trim(),
            @"(?:^|[/\\])[^/\\]*\.(?:png|jpe?g|jfif|gif|webp|svgz?|ico|bmp|tiff?|avif|heic|heif)(?:[?#].*)?$",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        static bool FilenameLabel(AutomationElement element, ControlType type, string text)
        {
            if (!IsAssetName(text)) return false;
            if (type == ControlType.Image) return true;
            if (type != ControlType.Button && type != ControlType.Hyperlink && type != ControlType.Text) return false;
            // A phrase ending in an extension can be a full instruction, e.g. "Download photo.png".
            if (text.Trim().Any(char.IsWhiteSpace)) return false;
            var parent = element;
            for (int depth = 0; depth < 8; depth++)
            {
                parent = TreeWalker.ControlViewWalker.GetParent(parent);
                if (parent == null) break;
                var kind = parent.Current.ControlType;
                if (kind == ControlType.ListItem || kind == ControlType.TreeItem || kind == ControlType.DataItem) return false;
                if (kind == ControlType.Window || kind == ControlType.Document) break;
            }
            return true;
        }
        int busy;
        bool disposed;
        public Automation()
        {
            var thread = new Thread(() => { foreach (var task in requests.GetConsumingEnumerable()) task(); })
                { IsBackground = true, Name = "EchoLen accessibility" };
            thread.SetApartmentState(ApartmentState.MTA); thread.Start();
        }
        public Task<T> Run<T>(Func<T> work)
        {
            var result = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            if (disposed || Interlocked.CompareExchange(ref busy, 1, 0) != 0)
            { result.SetException(new InvalidOperationException("The application is still responding. Try again in a moment.")); return result.Task; }
            if (!requests.TryAdd(() =>
            {
                try { result.SetResult(work()); }
                catch (Exception e) { result.SetException(e); }
                finally { Interlocked.Exchange(ref busy, 0); }
            })) { Interlocked.Exchange(ref busy, 0); result.SetException(new InvalidOperationException("Reader is busy.")); }
            return result.Task;
        }
        public Task<Target> AtPoint(Native.Point point, bool oneLine) => Run(() =>
        {
            elements.Clear();
            return ReadPoint(point, oneLine);
        });
        Target ReadPoint(Native.Point point, bool oneLine)
        {
            var location = new Point(point.X, point.Y);
            var element = AutomationElement.FromPoint(location);
            return Read(element, oneLine ? (Point?)location : null, point);
        }
        public Task<List<Target>> Snapshot(IntPtr window) => Run(() =>
        {
            elements.Clear();
            if (window == IntPtr.Zero) return new List<Target>();
            var root = AutomationElement.FromHandle(window);
            var walker = TreeWalker.ControlViewWalker;
            var queue = new Queue<AutomationElement>(); queue.Enqueue(root);
            var result = new List<Target>(); var timer = Stopwatch.StartNew(); int visited = 0;
            while (queue.Count > 0 && visited++ < 1600 && timer.ElapsedMilliseconds < 1800)
            {
                var item = queue.Dequeue();
                try
                {
                    if (item.Current.ProcessId == Process.GetCurrentProcess().Id || item.Current.IsOffscreen) continue;
                    var type = item.Current.ControlType;
                    var child = walker.GetFirstChild(item);
                    bool collect = type == ControlType.Text || type == ControlType.Button || type == ControlType.Edit ||
                        type == ControlType.Hyperlink || type == ControlType.CheckBox || type == ControlType.RadioButton ||
                        type == ControlType.ListItem || type == ControlType.TreeItem || type == ControlType.TabItem ||
                        type == ControlType.MenuItem || type == ControlType.ComboBox || type == ControlType.Slider ||
                        type == ControlType.DataItem || type == ControlType.Image || (child == null && type != ControlType.Window);
                    if (collect)
                    {
                        var target = Read(item, null);
                        if (target != null && !result.Any(t => t.Text == target.Text &&
                            Math.Abs(t.X - target.X) < 3 && Math.Abs(t.Y - target.Y) < 3)) result.Add(target);
                    }
                    int siblings = 0;
                    while (child != null && siblings++ < 600 && timer.ElapsedMilliseconds < 1800)
                    {
                        queue.Enqueue(child); child = walker.GetNextSibling(child);
                    }
                }
                catch (ElementNotAvailableException) { }
                catch (InvalidOperationException) { }
            }
            // A control and its own label are a single destination, not two arrow stops.
            return result.Where(t => !result.Any(p => p.Id != t.Id && p.Actionable && !t.Actionable &&
                p.Text == t.Text && p.X <= t.X + 2 && p.Y <= t.Y + 2 && p.Right >= t.Right - 2 && p.Bottom >= t.Bottom - 2)).ToList();
        });
        static bool IsEditable(AutomationElement element)
        {
            var info = element.Current;
            if (info.ControlType != ControlType.Edit || !info.IsEnabled || !info.IsKeyboardFocusable || info.IsPassword) return false;
            if (element.TryGetCurrentPattern(ValuePattern.Pattern, out var value))
                return !((ValuePattern)value).Current.IsReadOnly;
            if (element.TryGetCurrentPattern(TextPattern.Pattern, out var text))
                return Equals(((TextPattern)text).DocumentRange.GetAttributeValue(TextPattern.IsReadOnlyAttribute), false);
            return false;
        }
        Target Read(AutomationElement element, Point? linePoint, Native.Point? pointer = null)
        {
            if (element == null) return null;
            var info = element.Current;
            if (info.ProcessId == Process.GetCurrentProcess().Id || info.IsPassword || info.IsOffscreen) return null;
            var rect = info.BoundingRectangle;
            if (rect.IsEmpty || rect.Width < 2 || rect.Height < 2) return null;
            bool hasLine = false;
            bool editable = IsEditable(element);
            string text = info.Name ?? "";
            object pattern;
            bool actionable = element.TryGetCurrentPattern(InvokePattern.Pattern, out pattern) ||
                element.TryGetCurrentPattern(TogglePattern.Pattern, out pattern) ||
                element.TryGetCurrentPattern(SelectionItemPattern.Pattern, out pattern) ||
                element.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out pattern) || info.ControlType == ControlType.Edit;
            if (element.TryGetCurrentPattern(TextPattern.Pattern, out pattern))
            {
                var document = (TextPattern)pattern;
                if (linePoint.HasValue)
                {
                    try
                    {
                        var range = document.RangeFromPoint(linePoint.Value);
                        range.ExpandToEnclosingUnit(TextUnit.Line);
                        text = range.GetText(1800);
                        var bounds = range.GetBoundingRectangles();
                        if (bounds.Length > 0 && bounds[0].Width > 0 && bounds[0].Height > 0) { rect = bounds[0]; hasLine = true; }
                    }
                    catch (InvalidOperationException) { if (string.IsNullOrWhiteSpace(text)) text = document.DocumentRange.GetText(1800); }
                    catch (NotSupportedException) { if (string.IsNullOrWhiteSpace(text)) text = document.DocumentRange.GetText(1800); }
                }
                else if (info.ControlType == ControlType.Document || string.IsNullOrWhiteSpace(text))
                {
                    string body = document.DocumentRange.GetText(1800);
                    if (!string.IsNullOrWhiteSpace(body)) text = body;
                }
            }
            if (string.IsNullOrWhiteSpace(text) && info.ControlType == ControlType.Edit && element.TryGetCurrentPattern(ValuePattern.Pattern, out pattern))
                text = ((ValuePattern)pattern).Current.Value;
            if (editable && string.IsNullOrWhiteSpace(text)) text = "Text field";
            bool image = info.ControlType == ControlType.Image;
            bool asset = FilenameLabel(element, info.ControlType, text);
            bool missing = string.IsNullOrWhiteSpace(text);
            bool needsOcr = asset || (missing && (image || info.ControlType == ControlType.Document || info.ControlType == ControlType.Custom));
            if (needsOcr)
            {
                string recognized = null, notice = null;
                if (RecognizePixels && pointer.HasValue)
                {
                    try { recognized = PointOcr.Read(rect, pointer.Value, linePoint.HasValue); }
                    catch (TimeoutException e) { notice = e.Message; }
                    catch (InvalidOperationException e) { notice = e.Message; }
                    catch (Exception) { notice = "Screen text could not be captured or recognized."; }
                    if (string.IsNullOrWhiteSpace(recognized) && notice == null) notice = "No readable text found here.";
                }
                text = !string.IsNullOrWhiteSpace(recognized) && !IsAssetName(recognized) ? recognized :
                    asset && ReadAssetNames ? (notice == null ? text : text + ". " + notice) : notice ?? (image || asset ? "Unidentified image." : RecognizePixels ? "Document text." : "");
            }
            text = Navigation.EnglishText(text, false);
            if (text.Length == 0) return null;
            var id = string.Join(".", element.GetRuntimeId()) + (hasLine ? ":line:" + Math.Round(rect.Y) : "");
            elements[id] = element;
            return new Target { Id = id, OriginalName = Navigation.EnglishText(info.Name, false), Text = text, X = rect.X, Y = rect.Y, Width = rect.Width, Height = rect.Height, Actionable = actionable, Editable = editable, NeedsOcr = RecognizePixels && needsOcr };
        }
        public Task<Target> ReadKeyboardTarget(Target target, IntPtr window) => Run(() =>
        {
            if (Native.GetForegroundWindow() != window || !elements.TryGetValue(target.Id, out var element))
                throw new InvalidOperationException("The window changed. Choose the item again.");
            var bounds = element.Current.BoundingRectangle;
            if (bounds.IsEmpty || element.Current.IsOffscreen || element.Current.IsPassword)
                throw new InvalidOperationException("This item is no longer available.");
            var point = new Native.Point { X = (int)(bounds.Left + bounds.Width / 2), Y = (int)(bounds.Top + bounds.Height / 2) };
            var hit = AutomationElement.FromPoint(new Point(point.X, point.Y));
            if (hit == null || !AutomationElement.Equals(hit, element))
                throw new InvalidOperationException("This item is covered. Choose it again when visible.");
            return Read(element, null, point) ?? throw new InvalidOperationException("No readable text.");
        });

        public Task<Activation> Activate(Target target) => Run(() => ActivateCurrent(target));

        public Task<Activation> ActivatePointed(Target expected, Native.Point point, bool oneLine) => Run(() =>
        {
            if (!Native.GetCursorPos(out var now) || !Native.SameSpot(now, point) || Native.MouseButtonDown())
                return new Activation { Message = "The pointer moved. Point and pause on the item again." };
            var current = ReadPoint(now, oneLine);
            if (current == null || current.Id != expected.Id || current.Text != expected.Text)
                return new Activation { Message = "The item under the pointer changed. Point and pause again." };
            return ActivateCurrent(current);
        });

        Activation ActivateCurrent(Target target)
        {
            AutomationElement element;
            if (target == null || !elements.TryGetValue(target.Id, out element)) return new Activation { Message = "Point to an item or choose one with the arrow keys first." };
            var currentName = Navigation.EnglishText(element.Current.Name, false);
            if (target.Actionable && currentName.Length > 0 && currentName != target.OriginalName && !target.Id.Contains(":line:"))
                return new Activation { Message = "The item changed. Select it again before activating." };
            var walker = TreeWalker.ControlViewWalker;
            for (int level = 0; element != null && level < 6; level++, element = walker.GetParent(element))
            {
                var current = element.Current;
                if (!current.IsEnabled || current.IsOffscreen) return new Activation { Message = "This item is unavailable. Select it again." };
                if (current.ControlType == ControlType.Window || current.ProcessId == Process.GetCurrentProcess().Id) break;
                object pattern;
                if (current.IsPassword) return new Activation { Message = "Password fields are not handled by EchoLen. Pause reading to type." };
                if (current.ControlType == ControlType.Edit && !IsEditable(element)) return new Activation { Message = "This field is read only or unavailable." };
                if (current.ControlType == ControlType.Edit || (current.ControlType == ControlType.Document && current.IsKeyboardFocusable))
                { element.SetFocus(); return new Activation { Success = true, Typing = true }; }
                string label = string.IsNullOrWhiteSpace(current.Name) ? target.Text : current.Name;
                if (current.ControlType == ControlType.RadioButton && element.TryGetCurrentPattern(SelectionItemPattern.Pattern, out pattern))
                    return SelectChoice((SelectionItemPattern)pattern, label);
                if (element.TryGetCurrentPattern(TogglePattern.Pattern, out pattern))
                {
                    var toggle = (TogglePattern)pattern;
                    var before = toggle.Current.ToggleState;
                    toggle.Toggle();
                    var after = toggle.Current.ToggleState;
                    if (after == before) return new Activation { Message = "Selection not confirmed." };
                    return new Activation { Success = true, Message = label + (after == ToggleState.On ? ", on." :
                        after == ToggleState.Off ? ", off." : ", partially selected.") };
                }
                if (element.TryGetCurrentPattern(InvokePattern.Pattern, out pattern))
                { ((InvokePattern)pattern).Invoke(); return new Activation { Success = true }; }
                if (element.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out pattern))
                {
                    var expand = (ExpandCollapsePattern)pattern;
                    if (expand.Current.ExpandCollapseState == ExpandCollapseState.Collapsed) expand.Expand(); else expand.Collapse();
                    return new Activation { Success = true };
                }
                if (element.TryGetCurrentPattern(SelectionItemPattern.Pattern, out pattern))
                return SelectChoice((SelectionItemPattern)pattern, label);
            }
            return new Activation { Message = "This text has no available action." };
        }
        static Activation SelectChoice(SelectionItemPattern choice, string label)
        {
            bool before = choice.Current.IsSelected;
            if (!before) choice.Select();
            return choice.Current.IsSelected
                ? new Activation { Success = true, Message = label + (before ? ", already selected." : ", selected.") }
                : new Activation { Message = "Selection not confirmed." };
        }
        public void Dispose() { disposed = true; requests.CompleteAdding(); }
    }
}
