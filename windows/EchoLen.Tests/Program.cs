using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using EchoLen.Desktop;
using EchoLen.Logic;

namespace EchoLen.Tests
{
    class Program
    {
        static int passed;
        static void Check(bool value, string name) { if (!value) throw new Exception(name); Console.WriteLine("PASS " + name); passed++; }
        static Target Item(string id, double x, double y, double w = 100, double h = 30) => new Target { Id = id, Text = id, X = x, Y = y, Width = w, Height = h };
        [STAThread] static int Main(string[] args)
        {
            if (args.Contains("--fixture")) { Fixture(); return 0; }
            try { Logic(); AutomationChecks().GetAwaiter().GetResult(); AppChecks().GetAwaiter().GetResult(); Console.WriteLine(passed + " checks passed."); return 0; }
            catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        }
        static void Logic()
        {
            Check(KeyboardPolicy.Capture(0x76, false, false, false, false), "F7 can enable microphone without reader navigation");
            Check(!KeyboardPolicy.Capture(0x76, true, false, true, false), "Modified F7 remains available to Windows");
            Check(KeyboardPolicy.Capture(0x1b, false, false, false, false, true), "Escape can turn off a voice-only session");
            Check(!KeyboardPolicy.Capture(0x28, false, false, false, false, true), "Microphone alone does not intercept ordinary arrows");
            Check(VoiceCommands.Parse("EchoLen next", .95f, false, false) == "next", "Wake phrase routes next command");
            Check(VoiceCommands.Parse("echo len previous", .95f, false, false) == "previous", "Spaced wake phrase is recognized");
            Check(VoiceCommands.Parse("next", .95f, false, false) == null, "Ordinary conversation cannot navigate without wake phrase");
            Check(VoiceCommands.Parse("EchoLen open", .4f, false, false) == null, "Low-confidence recognition cannot activate");
            Check(VoiceCommands.Parse("EchoLen open", .95f, true, false) == null, "Read-aloud content cannot open controls");
            Check(VoiceCommands.Parse("EchoLen next", .95f, true, false) == null, "Read-aloud content cannot move selection");
            Check(VoiceCommands.Parse("EchoLen stop", .95f, true, false) == "stop", "Stop remains available during reading");
            Check(VoiceCommands.Parse("EchoLen open", .95f, false, true) == null, "Audio tail cannot activate after output ends");
            Check(VoiceCommands.Parse("EchoLen voice off", .95f, false, false) == "voice off", "Microphone can be turned off by voice");
            Check(VoiceCommands.Parse("EchoLen delete everything", .95f, false, false) == null, "Unlisted speech never becomes arbitrary commands");
            Check(EchoLen.Desktop.Automation.IsAssetName("https://site.invalid/media/img.AVIF#preview"), "Identify AVIF URLs with fragments");
            Check(!EchoLen.Desktop.Automation.IsAssetName("Open the image to review your answer"), "Keep meaningful button names");
            const string rows = "5\t1\t1\t1\t1\t1\t5\t2\t80\t12\t98\tMercury\n5\t1\t1\t1\t2\t1\t5\t25\t80\t12\t98\tVenus";
            Check(PointOcr.SelectText(rows, true, 10, 10) == "Mercury", "Two recognized rows: pointer on first reads first");
            Check(PointOcr.SelectText(rows, true, 10, 30) == "Venus", "Pointer on second reads second");
            Check(PointOcr.SelectText(rows, false, 10, 30) == "Mercury Venus", "Item mode keeps all recognized lines");
            const string split = "5\t1\t1\t1\t1\t1\t10\t10\t80\t15\t97\tMercury\n5\t1\t1\t1\t1\t2\t310\t10\t60\t15\t98\tVenus";
            Check(PointOcr.SelectText(split, true, 45, 15) == "Mercury" && PointOcr.SelectText(split, true, 335, 15) == "Venus", "Side by side OCR choices follow pointer column");
            var queue = new PendingNavigation();
            bool busy = true;
            string sequence = "";
            queue.Enqueue(() => { sequence += "move"; busy = true; });
            queue.Enqueue(() => sequence += "-open");
            queue.Resume(() => busy);
            Check(sequence == "", "Busy navigation retains both inputs");
            busy = false; queue.Resume(() => busy);
            Check(sequence == "move", "Pending Enter waits for movement to finish");
            busy = false; queue.Resume(() => busy);
            Check(sequence == "move-open", "Enter resumes after arrow selection");
            queue.Enqueue(() => sequence += "-stale"); queue.Clear(); queue.Resume(() => false);
            Check(sequence == "move-open", "Invalidated navigation cannot open an old item");
            Check(queue.Count == 0, "No queued input remains after cancellation");
            Check(KeyboardPolicy.Capture(0x74, false, false, true, false), "F5 defaults to next input in keyboard mode");
            Check(!KeyboardPolicy.Capture(0x74, false, false, false, false), "F5 works normally while typing");
            Check(!KeyboardPolicy.Capture(0x74, false, true, true, false), "F5 is not captured in the settings panel");
            Check(KeyboardPolicy.Capture(0x72, false, false, true, false, false, 0x72), "Customized next input shortcut is captured");
            Check(!KeyboardPolicy.Capture(0x74, false, false, true, false, false, 0x72), "Changing shortcut releases the old key");
            Check(!KeyboardPolicy.Capture(0x74, false, false, true, false, false, -1), "Disabled shortcut releases default key");
            Check(!KeyboardPolicy.Capture(0x74, true, false, true, false), "Modified F5 is not captured");
            Check(InputShortcut.Normalize(0) == 0x74 && InputShortcut.Label(0) == "F5", "Existing preferences get default shortcut");
            var question = Item("question", 20, 60);
            var answer = Item("answer", 20, 100); answer.Editable = true;
            var nextAnswer = Item("next answer", 20, 180); nextAnswer.Editable = true;
            var readonlyAnswer = Item("read only", 20, 80);
            var fields = new[] { nextAnswer, question, answer, readonlyAnswer };
            Check(Navigation.NextEditable(fields, null) == answer, "First shortcut selects first editable field");
            Check(Navigation.NextEditable(fields, question) == answer, "Shortcut skips intervening noneditable text");
            Check(Navigation.NextEditable(fields, answer) == nextAnswer, "Second shortcut advances to next editable field");
            Check(Navigation.NextEditable(fields, nextAnswer) == null, "Last editable field does not wrap unexpectedly");
            var positions = new WindowPositions();
            var winA = new IntPtr(1); var winB = new IntPtr(2);
            positions.Remember(winA, answer); positions.Remember(winB, question);
            var movedAnswer = Item("answer", 50, 300); movedAnswer.Editable = true;
            Check(positions.Restore(winA, new[] { movedAnswer }) == movedAnswer, "Window resume uses new geometry from fresh snapshot");
            Check(positions.Restore(winB, fields) == question, "Different windows remember separate selections");
            movedAnswer.Text = "Changed answer";
            Check(positions.Restore(winA, new[] { movedAnswer }) == null && !positions.Has(winA), "Changed text invalidates remembered target");
            positions.Clear();
            Check(!positions.Has(winB), "Ending session clears remembered selections");
            var grammar = new System.Speech.Recognition.Grammar(VoiceNavigator.BuildGrammar(new System.Globalization.CultureInfo("en-US")));
            Check(grammar != null, "English command grammar compiles without a microphone");
            Check(!KeyboardPolicy.Capture(0x28, false, false, false, true), "Hover mode leaves ordinary arrows alone");
            Check(!KeyboardPolicy.Capture(0x28, true, false, true, false), "Modified arrows pass through unchanged");
            Check(!KeyboardPolicy.Capture(0x2c, false, false, true, false), "Print Screen is never intercepted");
            Check(!KeyboardPolicy.Capture(0x09, true, false, true, false), "Alt Tab passes through");
            Check(!KeyboardPolicy.Capture(0x0d, false, false, false, false), "Enter restored after leaving keyboard mode");
            Check(KeyboardPolicy.Capture(0x28, false, false, true, false), "Unmodified reader arrow is handled");
            Check(!KeyboardPolicy.Capture(0x28, false, true, true, false), "Settings widgets keep their own arrows");
            Check(KeyboardPolicy.Capture(0x1b, false, true, false, true), "Escape can pause pointing even from settings");
            var a = Item("a", 280, 50);
            var b = Item("b", 300, 120);
            var side = Item("side", 0, 85);
            var right = Item("right", 500, 57);
            var all = new[] { a, side, b, right };
            Check(Navigation.Next(all, a, "Down") == b, "Down stays in offset column instead of detouring through sidebar");
            Check(Navigation.Next(all, b, "Up") == a, "Up returns in the same column");
            Check(Navigation.Next(all, a, "Right") == right, "Right finds an offset row");
            Check(Navigation.Next(new[] { a, side }, a, "Down") == side, "Diagonal item remains reachable when no column matches");
            Check(Navigation.Next(all, null, "Down") == a, "Initial selection starts at top visible item");
            Check(Navigation.Next(new Target[0], null, "Down") == null, "Empty view is safe");
            Check(Navigation.EnglishText("搜索 Search 中文", true) == "Search", "English demo skips Chinese text");
            Check(Navigation.EnglishText("你好", true) == "", "Chinese-only label stays silent");
            Check(Navigation.EnglishText("你好", false) == "你好", "Other languages remain available when enabled");
            var history = new ReadingHistory();
            var first = history.Begin("item:hello");
            Check(first != 0 && history.Begin("item:hello") == 0, "Repeated pointer does not restart pending speech");
            history.Finish(first, false);
            var retry = history.Begin("item:hello");
            Check(retry != 0, "Interrupted reading can be retried");
            history.Finish(retry, true);
            Check(history.Begin("item:hello") == 0, "Completed reading stays quiet");
            Check(history.Begin("other:hello") != 0, "Same words in another item are not globally suppressed");
            Check(history.Begin("item:hello", true) != 0, "Explicit repeat works");
            var stale = history.Begin("old"); var latest = history.Begin("new");
            history.Finish(stale, true); history.Finish(latest, false);
            Check(history.Begin("old") != 0, "Stale completion cannot mark another reading heard");
            history.Clear(); Check(history.Begin("item:hello") != 0, "Exit clears reading history");
        }
        [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);

        static async Task PointingChecks(EchoLen.Desktop.Automation reader, IntPtr window)
        {
            Native.GetCursorPos(out var original);
            try
            {
                var targets = await reader.Snapshot(window);
                var beta = targets.First(t => t.Text == "Option Beta");
                var alpha = targets.First(t => t.Text == "Option Alpha");
                // The left edge hits the radio itself even when the text has a separate provider.
                var point = new Native.Point { X = (int)alpha.X + 8, Y = (int)alpha.Cy };
                Check(SetCursorPos(point.X, point.Y), "Windows test desktop accepts pointer input");
                var pointed = await reader.AtPoint(point, true);
                Check(pointed?.Text == "Option Alpha", "Point and pause resolves the radio at the cursor");
                Check((await reader.ActivatePointed(pointed, point, true)).Success, "Open activates the pointed option without arrow navigation");
                var selected = await reader.Run(() =>
                {
                    var root = AutomationElement.FromHandle(window);
                    var radio = root.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, "Option Alpha"));
                    return ((SelectionItemPattern)radio.GetCurrentPattern(SelectionItemPattern.Pattern)).Current.IsSelected;
                });
                Check(selected, "Mouse-targeted activation actually selects Option Alpha");
                SetCursorPos((int)beta.X + 8, (int)beta.Cy);
                Check(!(await reader.ActivatePointed(pointed, point, true)).Success, "Moving to another option invalidates the old mouse target");
                var changedPoint = new Native.Point { X = (int)beta.X + 8, Y = (int)beta.Cy };
                Check(!(await reader.ActivatePointed(pointed, changedPoint, true)).Success, "Open rejects a different control under the same reported point");
            }
            finally { SetCursorPos(original.X, original.Y); }
        }
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string className, string title);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extra);

        static async Task WaitForOutline(Process app, Native.Point point)
        {
            for (int i = 0; i < 300; i++)
            {
                var handle = FindWindow(null, "EchoLen reading outline");
                Native.GetWindowThreadProcessId(handle, out var pid);
                if (pid == app.Id && IsWindowVisible(handle) && Native.GetWindowRect(handle, out var rect) &&
                    rect.Left <= point.X && point.X < rect.Right && rect.Top <= point.Y && point.Y < rect.Bottom) return;
                await Task.Delay(100);
            }
            var last = FindWindow(null, "EchoLen reading outline");
            Native.GetWindowRect(last, out var bounds);
            Native.GetCursorPos(out var cursor);
            var hit = AutomationElement.FromPoint(new Point(cursor.X, cursor.Y));
            throw new Exception($"Reading outline at {point.X},{point.Y} missing. Cursor {cursor.X},{cursor.Y} hit {hit?.Current.Name}; outline {last} visible {IsWindowVisible(last)} bounds {bounds.Left},{bounds.Top},{bounds.Right},{bounds.Bottom}; app exited {app.HasExited}.");
        }
        static async Task NativeMouseChecks(EchoLen.Desktop.Automation reader, IntPtr window)
        {
            var exe = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "EchoLen-Desktop.exe");
            Native.GetCursorPos(out var original);
            using (var app = Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false }))
            {
                try
                {
                    for (int i = 0; i < 100; i++) { app.Refresh(); if (app.MainWindowHandle != IntPtr.Zero) break; await Task.Delay(100); }
                    var panelHandle = app.MainWindowHandle;
                    if (panelHandle == IntPtr.Zero) throw new Exception("Reader settings did not appear.");
                    // Wait for UI initialization, hide the panel as a user would, then move the pointer.
                    await Task.Delay(700);
                    var panel = await reader.Snapshot(panelHandle);
                    if (!(await reader.Activate(panel.First(t => t.Text == "Hide to tray"))).Success)
                        throw new Exception("Could not hide the reader settings.");
                    for (int i = 0; i < 40 && IsWindowVisible(panelHandle); i++) await Task.Delay(100);
                    Check(!IsWindowVisible(panelHandle), "Reader is running with its settings hidden");
                    var items = await reader.Snapshot(window);
                    var beta = items.First(t => t.Text == "Option Beta");
                    var field = items.First(t => t.Text == "Type here");
                    var file = items.First(t => t.Text == "Practice essay.txt");
                    var radioPoint = new Native.Point { X = (int)beta.X + 8, Y = (int)beta.Cy };
                    Native.SetForegroundWindow(window);
                    SetCursorPos(radioPoint.X + 50, radioPoint.Y + 40);
                    await Task.Delay(650);
                    SetCursorPos(radioPoint.X, radioPoint.Y);
                    await WaitForOutline(app, radioPoint);
                    mouse_event(2, 0, 0, 0, UIntPtr.Zero);
                    mouse_event(4, 0, 0, 0, UIntPtr.Zero);
                    await Task.Delay(200);
                    bool clicked = await reader.Run(() =>
                    {
                        var radio = AutomationElement.FromHandle(window).FindFirst(TreeScope.Descendants,
                            new PropertyCondition(AutomationElement.NameProperty, "Option Beta"));
                        return ((SelectionItemPattern)radio.GetCurrentPattern(SelectionItemPattern.Pattern)).Current.IsSelected;
                    });
                    Check(clicked, "Native mouse click through the actual EchoLen outline selects the other radio");

                    var filePoint = new Native.Point { X = (int)file.X + 12, Y = (int)file.Cy };
                    SetCursorPos(filePoint.X, filePoint.Y);
                    await WaitForOutline(app, filePoint);
                    for (int click = 0; click < 2; click++)
                    {
                        mouse_event(2, 0, 0, 0, UIntPtr.Zero);
                        mouse_event(4, 0, 0, 0, UIntPtr.Zero);
                        await Task.Delay(60);
                    }
                    var afterDoubleClick = await reader.Snapshot(window);
                    Check(afterDoubleClick.Any(t => t.Text == "Essay opened by double-click"), "Native double-click on the outlined file item opens it");

                    var start = new Native.Point { X = (int)field.X + 5, Y = (int)field.Cy };
                    SetCursorPos(start.X, start.Y);
                    await WaitForOutline(app, start);
                    mouse_event(2, 0, 0, 0, UIntPtr.Zero);
                    try
                    {
                        for (int step = 1; step <= 10; step++)
                        { SetCursorPos(start.X + step * 7, start.Y); await Task.Delay(35); }
                    }
                    finally { mouse_event(4, 0, 0, 0, UIntPtr.Zero); }
                    await Task.Delay(300);
                    string selection = await reader.Run(() =>
                    {
                        var fieldElement = AutomationElement.FromHandle(window).FindFirst(TreeScope.Descendants,
                            new PropertyCondition(AutomationElement.NameProperty, "Type here"));
                        var pattern = (TextPattern)fieldElement.GetCurrentPattern(TextPattern.Pattern);
                        return string.Concat(pattern.GetSelection().Select(range => range.GetText(-1)));
                    });
                    Check(selection.Contains("here"), "Native mouse drag through the reading outline selects editable text");
                }
                finally
                {
                    if (!app.HasExited) { app.Kill(); app.WaitForExit(3000); }
                    SetCursorPos(original.X, original.Y);
                }
            }
        }
        static async Task AutomationChecks()
        {
            using (var fixture = Process.Start(new ProcessStartInfo(System.Reflection.Assembly.GetExecutingAssembly().Location, "--fixture") { UseShellExecute = false }))
            using (var reader = new EchoLen.Desktop.Automation())
            {
                try
                {
                    for (int i = 0; i < 80; i++) { fixture.Refresh(); if (fixture.MainWindowHandle != IntPtr.Zero) break; await Task.Delay(100); }
                    fixture.Refresh(); var window = fixture.MainWindowHandle;
                    Check(window != IntPtr.Zero, "Separate native WPF fixture started");
                    var items = await reader.Snapshot(window);
                    var beta = items.FirstOrDefault(t => t.Text == "Option Beta");
                    Check(beta != null, "UI Automation discovers quiz radio option");
                    var result = await reader.Activate(beta);
                    Check(result.Success && result.Message == "Option Beta, selected.", "Native option confirms selected label");
                    Check((await reader.Activate(beta)).Message == "Option Beta, already selected.", "Repeating selection reports existing state");
                    var chosen = await reader.Run(() =>
                    {
                        var root = AutomationElement.FromHandle(window);
                        var option = root.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, "Option Beta"));
                        object pattern;
                        if (option.TryGetCurrentPattern(SelectionItemPattern.Pattern, out pattern)) return ((SelectionItemPattern)pattern).Current.IsSelected;
                        if (option.TryGetCurrentPattern(TogglePattern.Pattern, out pattern)) return ((TogglePattern)pattern).Current.ToggleState == ToggleState.On;
                        return false;
                    });
                    Check(chosen, "Radio is actually selected, beyond successful method return");
                    var field = items.First(t => t.Text == "Type here");
                    Check(field.Editable, "Native editable field is discovered");
                    var blank = items.First(t => t.Text == "Text field");
                    Check(blank.Editable && Navigation.NextEditable(items, field) == blank, "Blank unlabeled field is a valid next input");
                    Check(!items.First(t => t.Text == "Read only sample").Editable, "Read-only field is excluded from input jumps");
                    Check((await reader.Activate(field)).Typing, "Enter on text field hands over for typing");
                    Check(!items.Any(t => t.Text.Contains("secret-password")), "Password contents never collected");
                    var button = items.First(t => t.Text == "Open sample");
                    Check((await reader.Activate(button)).Success, "Native button invoke works");
                    await Task.Delay(200);
                    var changed = await reader.Snapshot(window);
                    Check(changed.Any(t => t.Text == "Sample opened"), "Button visibly performed its action");
                    Check(changed.Any(t => t.Text == "Download photo.png"), "Action label ending in an image extension remains readable");
                    Check(changed.Any(t => t.OriginalName == "scan_002.png" && t.Text == "Unidentified image."), "Standalone filename exposed as plain text is filtered");
                    Check(changed.Any(t => t.Text == "holiday.jpg"), "Filename in a list stays available");
                    var image = changed.First(t => t.OriginalName == "scan_0137.avif");
                    var imagePoint = new Native.Point { X = (int)image.Cx, Y = (int)image.Cy };
                    reader.ReadAssetNames = true;
                    Check((await reader.AtPoint(imagePoint, false)).Text == "scan_0137.avif", "Explicit filename preference reads original label");
                    reader.ReadAssetNames = false; reader.RecognizePixels = true;
                    Native.SetForegroundWindow(window);
                    await Task.Delay(400);
                    var keyboardImage = (await reader.Snapshot(window)).First(t => t.OriginalName == "scan_0137.avif");
                    var keyboardRecognition = await reader.ReadKeyboardTarget(keyboardImage, window);
                    Console.WriteLine("Keyboard OCR: " + keyboardRecognition.Text);
                    Check(keyboardImage.NeedsOcr && keyboardRecognition.Text.Contains("PRACTICE READING"), "Keyboard snapshot selection recognizes actual image without moving the mouse");
                    var recognized = await reader.AtPoint(imagePoint, false);
                    if (recognized?.Text != "PRACTICE READING")
                    {
                        string raw = PointOcr.Read(new Rect(image.X, image.Y, image.Width, image.Height), imagePoint, false);
                        Console.WriteLine("Fixture OCR: engine=" + PointOcr.EnginePath() + " result=" + raw + " reader=" + recognized?.Text);
                    }
                    Check(recognized?.Text.Contains("PRACTICE READING") == true, "Local OCR reads text from actual image pixels");
                    var firstLine = new Native.Point { X = (int)image.X + 40, Y = (int)image.Y + 14 };
                    Check((await reader.AtPoint(firstLine, true)).Text == "PRACTICE READING", "Pointer on first of two image rows reads only first row");
                    var secondLine = new Native.Point { X = firstLine.X, Y = (int)image.Y + 38 };
                    Check((await reader.AtPoint(secondLine, true)).Text == "SECOND ANSWER", "Pointer on second image row reads only second row");
                    reader.RecognizePixels = false;
                    await PointingChecks(reader, window);
                    await NativeMouseChecks(reader, window);
                }
                finally { if (!fixture.HasExited) { fixture.Kill(); fixture.WaitForExit(3000); } }
            }
        }
        static async Task AppChecks()
        {
            var executable = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "EchoLen-Desktop.exe");
            using (var process = Process.Start(new ProcessStartInfo(executable) { UseShellExecute = false }))
            using (var reader = new EchoLen.Desktop.Automation())
            {
                try
                {
                    for (int i = 0; i < 100; i++) { process.Refresh(); if (process.MainWindowHandle != IntPtr.Zero) break; await Task.Delay(100); }
                    process.Refresh(); var handle = process.MainWindowHandle;
                    Check(handle != IntPtr.Zero && !process.HasExited, "Actual desktop app starts with a visible panel");
                    await Task.Delay(1000);
                    var controls = await reader.Snapshot(handle);
                    Check(controls.Any(t => t.Text.StartsWith("Microphone off")), "Actual app starts with microphone off");
                    var pause = controls.First(t => t.Text == "Pause pointing");
                    Check((await reader.Activate(pause)).Success, "Actual app pause button invokes without blocking UI");
                    await Task.Delay(200);
                    controls = await reader.Snapshot(handle);
                    Check(controls.Any(t => t.Text == "Start pointing"), "Pointing pause changes the visible control");
                    Check((await reader.Activate(controls.First(t => t.Text == "Start pointing"))).Success, "Pointing resumes from the actual panel");
                    await Task.Delay(200);
                    controls = await reader.Snapshot(handle);
                    var quit = controls.First(t => t.Text == "Quit EchoLen");
                    // Invoke may close its provider before returning; process exit is the assertion.
                    try { await reader.Activate(quit); } catch (ElementNotAvailableException) { }
                    Check(process.WaitForExit(5000), "Quit closes actual desktop app and releases hooks");
                }
                finally { if (!process.HasExited) { process.Kill(); process.WaitForExit(3000); } }
            }
        }
        static void Fixture()
        {
            var app = new Application();
            var stack = new StackPanel { Margin = new Thickness(25) };
            stack.Children.Add(new RadioButton { Content = "Option Alpha", GroupName = "quiz", Margin = new Thickness(8), FontSize = 20 });
            stack.Children.Add(new RadioButton { Content = "Option Beta", GroupName = "quiz", Margin = new Thickness(8), FontSize = 20 });
            var text = new TextBox { Text = "Type here", Margin = new Thickness(8) };
            AutomationProperties.SetName(text, "Type here"); stack.Children.Add(text);
            var password = new PasswordBox { Password = "secret-password", Margin = new Thickness(8) }; stack.Children.Add(password);
            var status = new TextBlock { Text = "Waiting" };
            var button = new Button { Content = "Open sample", Margin = new Thickness(8) };
            button.Click += (s, e) => status.Text = "Sample opened";
            var files = new ListBox();
            var file = new ListBoxItem { Content = "Practice essay.txt" };
            file.MouseDoubleClick += (s, e) => status.Text = "Essay opened by double-click";
            files.Items.Add(file);
            stack.Children.Add(button); stack.Children.Add(files); stack.Children.Add(status);
            var pixels = new System.Windows.Media.Imaging.BitmapImage();
            using (var sample = new System.Drawing.Bitmap(380, 52))
            using (var g = System.Drawing.Graphics.FromImage(sample))
            using (var font = new System.Drawing.Font("Arial", 15))
            using (var stream = new System.IO.MemoryStream())
            {
                g.Clear(System.Drawing.Color.White);
                g.DrawString("PRACTICE READING", font, System.Drawing.Brushes.Black, 6, 1);
                g.DrawString("SECOND ANSWER", font, System.Drawing.Brushes.Black, 6, 26);
                sample.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
                stream.Position = 0;
                pixels.BeginInit(); pixels.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                pixels.StreamSource = stream; pixels.EndInit();
            }
            var picture = new Image { Source = pixels, Width = 380, Height = 52 };
            AutomationProperties.SetName(picture, "scan_0137.avif");
            stack.Children.Add(picture);
            stack.Children.Add(new Button { Content = "Download photo.png" });
            stack.Children.Add(new TextBlock { Text = "scan_002.png" });
            files.Items.Add(new ListBoxItem { Content = "holiday.jpg" });
            stack.Children.Add(new TextBox { Margin = new Thickness(8) });
            var readOnly = new TextBox { Text = "Read only sample", IsReadOnly = true, Margin = new Thickness(8) };
            AutomationProperties.SetName(readOnly, "Read only sample"); stack.Children.Add(readOnly);
            app.Run(new Window { Title = "EchoLen UI Automation test fixture", Width = 600, Height = 580, Content = stack });
        }
    }
}
