using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using EchoLen.Logic;
using Forms = System.Windows.Forms;

namespace EchoLen.Desktop
{
    public partial class MainWindow : Window
    {
        readonly Settings settings = Settings.Load();
        readonly ReadingHistory history = new ReadingHistory();
        readonly WindowPositions positions = new WindowPositions();
        readonly DispatcherTimer selectionSpeech = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(160) };
        readonly Automation automation = new Automation();
        readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        readonly Outline outline = new Outline();
        readonly MediaPlayer promptPlayer = new MediaPlayer();
        readonly bool background;
        Speaker speaker;
        VoiceNavigator voiceNavigator;
        DateTime outputEnded = DateTime.MinValue;
        Native.Keyboard keyboard;
        Forms.NotifyIcon tray;
        Target selected;
        List<Target> items = new List<Target>();
        List<VoiceChoice> voices = new List<VoiceChoice>();
        IntPtr targetWindow, lastExternalWindow;
        Native.Point lastPoint;
        Native.Point? selectedAt;
        DateTime movedAt = DateTime.UtcNow;
        bool hover = true, navigating, initialized, closing, querying, pointRead, holdHover, mouseWasDown;
        bool speechActive;
        bool speaking
        {
            get => speechActive;
            set { speechActive = value; voiceNavigator?.SetOutput(value); }
        }
        bool readingPassage, suppressSelectionSpeech;
        long generation, voiceGeneration;
        string lastReading, lastHistoryKey;
        string stateMessage;

        public MainWindow(bool background)
        {
            this.background = background;
            InitializeComponent();
            Loaded += LoadedWindow; Closing += CloseWindow;
        }
        void LoadedWindow(object sender, RoutedEventArgs e)
        {
            NamesBox.IsChecked = automation.ReadAssetNames = settings.ReadAssetNames;
            OcrBox.IsChecked = automation.RecognizePixels = settings.RecognizePixels;
            OcrStatus.Text = "Checking local OCR languages…";
            Task.Run(PointOcr.EngineStatus).ContinueWith(t => Dispatcher.BeginInvoke(new Action(() => OcrStatus.Text = t.Result)),
                TaskContinuationOptions.OnlyOnRanToCompletion);
            EnglishBox.IsChecked = settings.EnglishOnly; HistoryBox.IsChecked = settings.AvoidRepeat;
            AlexBox.IsChecked = settings.AlexPrompts; UnitList.SelectedIndex = settings.OneLine ? 1 : 0;
            InputKeyList.ItemsSource = InputShortcut.Keys.Select(InputShortcut.Label).ToList();
            InputKeyList.SelectedIndex = Array.IndexOf(InputShortcut.Keys, InputShortcut.Normalize(settings.InputKey));
            selectionSpeech.Tick += (s, a) =>
            {
                selectionSpeech.Stop();
                if (!closing && !suppressSelectionSpeech && navigating && !querying && pendingInputs.Count == 0 && selected != null &&
                    !selectedAt.HasValue && Native.GetForegroundWindow() == targetWindow) ReadSelected(false);
            };
            RateSlider.Value = settings.Rate; StartupBox.IsChecked = Settings.AutoStart;
            speaker = new Speaker(Dispatcher);
            speaker.Error += message => { speaking = false; outputEnded = DateTime.UtcNow; history.Cancel(); StatusText.Text = message; };
            speaker.Voices(list => { voices = list; RefreshVoices(); });
            voiceNavigator = new VoiceNavigator(Dispatcher);
            voiceNavigator.Status += message =>
            {
                MicrophoneText.Text = message;
                VoiceButton.Content = voiceNavigator.Enabled ? "Disable voice · F7" : "Enable voice · F7";
                if (message.StartsWith("Voice unavailable:", StringComparison.Ordinal))
                    Say("Voice navigation unavailable. Check your microphone and installed English speech recognizer in Windows settings. You can still use F8 and the arrow keys.");
                else if (message.StartsWith("Listening", StringComparison.Ordinal))
                    Say("Voice navigation on. Say the app name followed by next, previous or open. During reading, say the app name followed by stop before giving another command.");
            };
            voiceNavigator.Command += ReceiveVoiceCommand;
            promptPlayer.MediaEnded += (s, a) => { speaking = false; outputEnded = DateTime.UtcNow; };
            promptPlayer.MediaFailed += (s, a) => { speaking = false; StatusText.Text = "Recording unavailable. Use Hear help to test your Windows voice."; };
            try
            {
                keyboard = new Native.Keyboard(CaptureKey, key => Dispatcher.BeginInvoke(new Action(() => HandleKey(key))));
            }
            catch (Exception error) { StatusText.Text = "Keyboard shortcuts unavailable: " + error.Message; }
            tray = new Forms.NotifyIcon { Icon = System.Drawing.Icon.ExtractAssociatedIcon(System.Reflection.Assembly.GetExecutingAssembly().Location),
                Text = "EchoLen — F6 opens settings", Visible = true };
            var menu = new Forms.ContextMenuStrip();
            menu.Items.Add("Show EchoLen", null, (s, a) => ShowPanel());
            menu.Items.Add("Pause reader", null, (s, a) => Pause());
            menu.Items.Add("Quit", null, (s, a) => Quit(s, null));
            tray.ContextMenuStrip = menu; tray.DoubleClick += (s, a) => ShowPanel();
            initialized = true; timer.Tick += Tick; timer.Start();
            Native.GetCursorPos(out lastPoint); RefreshStatus();
            Say(settings.WelcomeSeen ? "EchoLen ready. F8 to navigate." :
                "EchoLen is ready. Point and pause to hear an item. Press F7 to enable voice navigation, or F8 for keyboard navigation. Escape pauses the reader and turns off the microphone. F6 opens settings.");
            if (!settings.WelcomeSeen) { settings.WelcomeSeen = true; Save(); }
            holdHover = true;
            if (background) Hide();
        }
        void RefreshVoices()
        {
            bool old = initialized; initialized = false;
            var list = voices.Where(v => !settings.EnglishOnly || v.Language == "en").ToList();
            VoiceList.ItemsSource = list;
            VoiceList.SelectedItem = list.FirstOrDefault(v => v.Name == settings.Voice) ?? list.FirstOrDefault();
            if (VoiceList.SelectedItem is VoiceChoice voice) settings.Voice = voice.Name;
            initialized = old;
            if (list.Count == 0) StatusText.Text = "No compatible Windows voice. Install an English speech voice in Windows Settings.";
        }
        bool CaptureKey(int key)
        {
            return KeyboardPolicy.Capture(key, false, Native.OwnWindow(Native.GetForegroundWindow()), navigating, hover, voiceNavigator?.Enabled == true, settings.InputKey);
        }
        void HandleKey(int key)
        {
            if (closing) return;
            switch (key)
            {
                case 0x75: ShowPanel(); return;
                case 0x76: ToggleVoiceNavigation(null, null); return;
                case 0x77: ToggleKeyboard(null, null); return;
                case 0x78: StopVoice(null, null); return;
                case 0x79: Repeat(null, null); return;
                case 0x1b: Pause(); return;
                case 0x0d: if (navigating) ActivateSelected(); return;
            }
            if (navigating && key == InputShortcut.Normalize(settings.InputKey)) { Move("Input"); return; }
            if (navigating && key >= 0x25 && key <= 0x28) Move(key == 0x25 ? "Left" : key == 0x26 ? "Up" : key == 0x27 ? "Right" : "Down");
        }
        async void Tick(object sender, EventArgs e)
        {
            if (!initialized || closing) return;
            IntPtr active = Native.GetForegroundWindow();
            if (active != IntPtr.Zero && !Native.OwnWindow(active))
            {
                lastExternalWindow = active;
                if (navigating && targetWindow != active) ChangeWindow(active);
            }
            Native.Point point; if (!Native.GetCursorPos(out point)) return;
            bool dragging = Native.MouseButtonDown();
            bool released = mouseWasDown && !dragging;
            mouseWasDown = dragging;
            bool moved = !Native.SameSpot(lastPoint, point);
            if (moved || dragging || released)
            {
                lastPoint = point; movedAt = DateTime.UtcNow; pointRead = false; holdHover = dragging;
                if (selectedAt.HasValue)
                {
                    selected = null; selectedAt = null; outline.Hide();
                    if (readingPassage) StopAudio();
                }
            }
            if (!hover || dragging || querying || pointRead || holdHover ||
                (DateTime.UtcNow - movedAt).TotalMilliseconds < 600) return;
            pointRead = true; querying = true;
            long version = generation;
            outline.Hide();
            try
            {
                var target = await WithTimeout(automation.AtPoint(point, settings.OneLine));
                if (version != generation || !hover || holdHover || Native.MouseButtonDown() ||
                    !Native.GetCursorPos(out var now) || !Native.SameSpot(now, point)) return;
                if (target == null)
                {
                    selected = null; selectedAt = null;
                    return;
                }
                selected = target; selectedAt = point;
                outline.Mark(target); ReadSelected(false);
            }
            catch (Exception error)
            {
                if (version == generation && hover && !closing)
                {
                    StatusText.Text = ReadableError(error);
                    if (settings.RecognizePixels) Say(StatusText.Text);
                }
            }
            finally { FinishQuery(); }
        }
        async Task<T> WithTimeout<T>(Task<T> work)
        {
            if (await Task.WhenAny(work, Task.Delay(2600)) != work)
            {
                // Observe eventual provider failure without allowing a late result to change the UI.
                _ = work.ContinueWith(t => { var ignored = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
                throw new TimeoutException("This application is not responding to the reader. You can still pause or quit EchoLen.");
            }
            return await work;
        }
        static string ReadableError(Exception error) => error is System.Windows.Automation.ElementNotAvailableException
            ? "The page changed. Use an arrow key to select again." : error.Message;
        readonly PendingNavigation pendingInputs = new PendingNavigation();

        bool WaitForQuery(Action retry)
        {
            if (!querying) return false;
            long session = generation;
            var window = Native.GetForegroundWindow();
            pendingInputs.Enqueue(() =>
            {
                if (!closing && session == generation && Native.GetForegroundWindow() == window) retry();
            });
            return true;
        }

        void FinishQuery()
        {
            querying = false;
            pendingInputs.Resume(() => querying);
        }

        void ChangeWindow(IntPtr active)
        {
            generation++; pendingInputs.Clear(); targetWindow = active; selected = null; selectedAt = null;
            items.Clear(); outline.Hide(); StopAudio(); holdHover = true;
            if (positions.Has(active)) RestoreWindow(active);
        }

        async void RestoreWindow(IntPtr active)
        {
            if (WaitForQuery(() => RestoreWindow(active))) return;
            long version = generation; querying = true;
            try
            {
                var fresh = await WithTimeout(automation.Snapshot(active));
                if (version != generation || !navigating || Native.GetForegroundWindow() != active) return;
                items = fresh;
                selected = positions.Restore(active, items);
                if (selected != null)
                {
                    outline.Mark(selected);
                    var label = Navigation.EnglishText(selected.Text, settings.EnglishOnly);
                    CurrentText.Text = label;
                    if (!suppressSelectionSpeech && pendingInputs.Count == 0)
                        Say("Resumed. " + (label.Length > 120 ? label.Substring(0, 120) + ". F10 repeats." : label));
                }
                else if (pendingInputs.Count == 0) Say("The previous item is no longer visible. Choose an item with the arrows.");
            }
            catch (Exception error)
            {
                if (version == generation && Native.GetForegroundWindow() == active)
                { positions.Forget(active); if (pendingInputs.Count == 0) Say(ReadableError(error)); }
            }
            finally { FinishQuery(); }
        }

        async void Move(string direction)
        {
            var active = Native.GetForegroundWindow();
            if (Native.OwnWindow(active) || active == IntPtr.Zero || !navigating) return;
            if (targetWindow != active) ChangeWindow(active);
            // Cancel the previous utterance immediately, including a deferred selection.
            StopAudio(); suppressSelectionSpeech = false; holdHover = true;
            if (WaitForQuery(() => Move(direction))) return;
            // A stationary pointer must not take back a keyboard or voice selection.
            holdHover = true;
            long version = generation; querying = true;
            try
            {
                items = await WithTimeout(automation.Snapshot(targetWindow));
                if (version != generation || !navigating || Native.GetForegroundWindow() != active) return;
                var origin = items.FirstOrDefault(t => t.Id == selected?.Id && t.OriginalName == selected.OriginalName);
                if (origin == null && selectedAt.HasValue)
                {
                    // Line targets and child labels can have a different ID than the snapshot item.
                    var point = selectedAt.Value;
                    origin = items.Where(t => t.X <= point.X && point.X < t.Right && t.Y <= point.Y && point.Y < t.Bottom)
                        .OrderBy(t => t.Width * t.Height).FirstOrDefault();
                }
                if (selected != null && origin == null && !selectedAt.HasValue)
                {
                    pendingInputs.Clear(); positions.Forget(active); selected = null; outline.Hide();
                    Say("The page changed. Choose the item again."); return;
                }
                var next = direction == "Input" ? Navigation.NextEditable(items, origin) : Navigation.Next(items, origin, direction);
                if (next == null)
                {
                    pendingInputs.Clear();
                    if (items.Count == 0) Prompt("empty", "No readable text found.");
                    else Say(direction == "Input" ? "No further visible text field. Scroll or select an earlier item." : "No further item in that direction.");
                    return;
                }
                if (next.NeedsOcr)
                {
                    outline.Hide();
                    next = await WithTimeout(automation.ReadKeyboardTarget(next, active));
                }
                if (version != generation || !navigating || Native.GetForegroundWindow() != active)
                { return; }
                selectedAt = null; selected = next; positions.Remember(active, next); outline.Mark(next);
                CurrentText.Text = Navigation.EnglishText(next.Text, settings.EnglishOnly);
                // Each move commits its target, but only the settled final target speaks.
                selectionSpeech.Stop(); if (!suppressSelectionSpeech) selectionSpeech.Start(); RefreshStatus();
            }
            catch (Exception error) { if (version == generation) { pendingInputs.Clear(); positions.Forget(active); selected = null; outline.Hide(); Say(ReadableError(error)); } }
            finally { FinishQuery(); }
        }
        void ReadSelected(bool force)
        {
            if (selected == null) { Say("Choose an item first."); return; }
            var text = Navigation.EnglishText(selected.Text, settings.EnglishOnly);
            CurrentText.Text = text.Length > 0 ? text : "No English text in this item.";
            if (text.Length == 0) { StopAudio(); return; }
            string key = selected.Id + "\n" + text;
            long ticket = history.Begin(key, force || !settings.AvoidRepeat);
            if (ticket == 0)
            {
                // A different completed target must not leave the previous target speaking.
                if (lastHistoryKey != key) StopAudio();
                return;
            }
            promptPlayer.Stop(); lastReading = text; lastHistoryKey = key; speaking = true; readingPassage = true;
            long request = ++voiceGeneration;
            speaker.Speak(text, settings, complete =>
            {
                if (request != voiceGeneration) return;
                speaking = false; readingPassage = false; outputEnded = DateTime.UtcNow; history.Finish(ticket, complete);
            });
        }
        async void ActivateSelected()
        {
            selectionSpeech.Stop();
            if (WaitForQuery(ActivateSelected)) return;
            if (selected == null) { Say("Point and pause on an item, or choose one with the arrow keys."); return; }
            var point = selectedAt;
            if (!point.HasValue && Native.GetForegroundWindow() != targetWindow) { selected = null; Say("The window changed. Select the item again."); return; }
            querying = true; long version = generation;
            StopAudio();
            try
            {
                Activation result;
                if (point.HasValue)
                {
                    outline.Hide();
                    result = await WithTimeout(automation.ActivatePointed(selected, point.Value, settings.OneLine));
                }
                else result = await WithTimeout(automation.Activate(selected));
                if (version != generation) return;
                pendingInputs.Clear();
                if (result.Success)
                {
                    positions.Forget(targetWindow); outline.Hide(); selected = null; selectedAt = null; items.Clear();
                    if (result.Typing)
                    {
                        navigating = false; hover = false; generation++; history.Clear();
                        Prompt("textField", "Text field ready. You can type now.");
                    }
                    else if (!string.IsNullOrEmpty(result.Message)) Say(result.Message);
                    else Prompt("opened", "Opened.");
                }
                else Say(result.Message ?? "This item could not be activated.");
                RefreshStatus();
            }
            catch (Exception error) { pendingInputs.Clear(); Say("Could not activate this item. " + ReadableError(error)); }
            finally { FinishQuery(); }
        }
        void StopAudio()
        {
            selectionSpeech.Stop();
            voiceGeneration++; history.Cancel(); speaking = false; readingPassage = false;
            outputEnded = DateTime.UtcNow;
            promptPlayer.Stop(); speaker?.Stop();
        }
        void Say(string text)
        {
            StopAudio(); stateMessage = text; speaking = true;
            long request = ++voiceGeneration;
            speaker?.Speak(text, settings, complete => { if (voiceGeneration == request) { speaking = false; outputEnded = DateTime.UtcNow; } });
        }
        void Prompt(string file, string fallback)
        {
            StopAudio(); stateMessage = fallback;
            var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "audio", file + ".mp3");
            if (!settings.AlexPrompts || !File.Exists(path)) { Say(fallback); return; }
            speaking = true; promptPlayer.Open(new Uri(path)); promptPlayer.Play();
        }
        void RefreshStatus()
        {
            StatusText.Text = navigating ? "Keyboard reading on · Esc exits" : hover ? "Point to read on · Esc pauses" : "Reader paused · F8 starts keyboard mode";
            HoverButton.Content = hover ? "Pause pointing" : "Start pointing";
        }
        void Pause(bool disableMicrophone = true)
        {
            if (disableMicrophone) voiceNavigator?.Disable();
            generation++; pendingInputs.Clear(); positions.Clear(); navigating = hover = false; selected = null; selectedAt = null; items.Clear();
            history.Clear(); StopAudio(); outline.Hide(); RefreshStatus();
            Say("Reader paused.");
        }
        void ToggleHover(object sender, RoutedEventArgs e)
        {
            generation++; pendingInputs.Clear(); positions.Clear(); hover = !hover; navigating = false; selected = null; selectedAt = null;
            history.Clear(); StopAudio(); outline.Hide(); pointRead = false; holdHover = true; RefreshStatus();
            Say(hover ? "Point to read is on. Move the pointer and pause to hear an item. Clicks work normally." : "Point to read is off.");
        }
        void ToggleKeyboard(object sender, RoutedEventArgs e)
        {
            if (navigating) { Pause(); return; }
            StartKeyboard(true);
        }
        void StartKeyboard(bool announce, bool keepPointedItem = false)
        {
            generation++; pendingInputs.Clear(); positions.Clear(); navigating = true; holdHover = true;
            if (!keepPointedItem || !selectedAt.HasValue) { selected = null; selectedAt = null; }
            items.Clear();
            history.Clear(); outline.Hide();
            var active = Native.GetForegroundWindow();
            targetWindow = Native.OwnWindow(active) ? lastExternalWindow : active;
            if (Native.OwnWindow(active))
            {
                if (targetWindow != IntPtr.Zero) Native.SetForegroundWindow(targetWindow);
                else { Hide(); targetWindow = Native.GetForegroundWindow(); }
            }
            RefreshStatus();
            if (announce) Say("Keyboard reading is on. Use the arrows to choose an item. Press Enter to activate. F10 repeats. Escape exits. Press Enter on a text field to type." + (InputShortcut.Normalize(settings.InputKey) == -1 ? "" : " " + InputShortcut.Label(settings.InputKey) + " jumps to the next text field."));
        }
        void ToggleVoiceNavigation(object sender, RoutedEventArgs e)
        {
            if (!initialized) return;
            StopAudio(); holdHover = true;
            if (voiceNavigator.Enabled) { voiceNavigator.Disable(); Say("Voice navigation off."); }
            else
            {
                // The microphone can operate alongside pointing. Keep the current target for "open".
                if (!hover && !navigating) { hover = true; pointRead = false; }
                RefreshStatus();
                voiceNavigator.Enable();
                Say("Starting voice navigation.");
            }
        }
        void ReceiveVoiceCommand(string phrase, float confidence, bool overlappedOutput)
        {
            if (closing || voiceNavigator == null || !voiceNavigator.Enabled) return;
            string command = VoiceCommands.Parse(phrase, confidence, speaking || overlappedOutput, (DateTime.UtcNow - outputEnded).TotalMilliseconds < 650);
            if (command == null) return;
            MicrophoneText.Text = "Heard: " + phrase;
            switch (command)
            {
                case "stop": StopVoice(null, null); break;
                case "voice off": voiceNavigator.Disable(); Say("Voice navigation off."); break;
                case "pause": Pause(false); break;
                case "settings": ShowPanel(); break;
                case "help": Say("Say the app name followed by next, previous, left, right, open, repeat, stop, pause, settings or voice off. While reading, stop first, then give the next command. Escape turns the microphone off."); break;
                case "repeat": Repeat(null, null); break;
                case "open": ActivateSelected(); break;
                case "start": StartKeyboard(false); Move("Down"); break;
                default:
                    if (!navigating) StartKeyboard(false, true);
                    else if (Native.OwnWindow(Native.GetForegroundWindow())) { Hide(); if (targetWindow != IntPtr.Zero) Native.SetForegroundWindow(targetWindow); }
                    Move(command == "previous" ? "Up" : command == "left" ? "Left" : command == "right" ? "Right" : "Down");
                    break;
            }
        }
        void StopVoice(object sender, RoutedEventArgs e) { suppressSelectionSpeech = true; pendingInputs.Clear(); StopAudio(); holdHover = true; RefreshStatus(); }
        void Repeat(object sender, RoutedEventArgs e)
        {
            selectionSpeech.Stop();
            if (WaitForQuery(() => Repeat(sender, e))) return;
            if (selected != null) ReadSelected(true);
            else Say(lastReading ?? stateMessage ?? "EchoLen is ready. Press F8 to begin.");
        }
        void VoiceChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!initialized || !(VoiceList.SelectedItem is VoiceChoice voice)) return;
            StopAudio(); settings.Voice = voice.Name; Save(); Say("This is your selected reading voice.");
        }
        void RateChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        { if (initialized) { settings.Rate = (int)RateSlider.Value; Save(); } }
        void InputKeyChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!initialized || InputKeyList.SelectedIndex < 0) return;
            settings.InputKey = InputShortcut.Keys[InputKeyList.SelectedIndex]; Save();
            Say(settings.InputKey == -1 ? "Next text field shortcut disabled." : InputShortcut.Label(settings.InputKey) + " jumps to the next visible text field in keyboard mode.");
        }
        void UnitChanged(object sender, SelectionChangedEventArgs e)
        { if (initialized) { settings.OneLine = UnitList.SelectedIndex == 1; pointRead = false; Save(); } }
        void SaveOptions(object sender, RoutedEventArgs e)
        {
            if (!initialized) return;
            settings.EnglishOnly = EnglishBox.IsChecked == true; settings.AvoidRepeat = HistoryBox.IsChecked == true;
            generation++; pendingInputs.Clear(); positions.Clear(); selected = null; selectedAt = null; pointRead = false; outline.Hide();
            settings.ReadAssetNames = automation.ReadAssetNames = NamesBox.IsChecked == true;
            settings.RecognizePixels = automation.RecognizePixels = OcrBox.IsChecked == true;
            settings.AlexPrompts = AlexBox.IsChecked == true; StopAudio(); history.Clear(); RefreshVoices(); Save();
        }
        void Save() { try { settings.Save(); } catch (Exception error) { StatusText.Text = "Could not save preferences: " + error.Message; } }
        void ChangeStartup(object sender, RoutedEventArgs e)
        {
            if (!initialized) return;
            try { Settings.AutoStart = StartupBox.IsChecked == true; }
            catch (Exception error) { StartupBox.IsChecked = Settings.AutoStart; StatusText.Text = "Could not update startup: " + error.Message; }
        }
        void ShowPanel() { Show(); WindowState = WindowState.Normal; Activate(); }
        void HideWindow(object sender, RoutedEventArgs e) => Hide();
        void Help(object sender, RoutedEventArgs e) => Say("Point and pause to hear an item. Mouse clicks work normally. F7 enables voice navigation. F8 starts keyboard reading. Arrows choose an item, Enter activates it, and Escape pauses reading and turns off the microphone. F9 stops speech. F10 repeats. F6 opens settings. Press Enter on a text field to type. Windows shortcuts and screenshots work normally." + (InputShortcut.Normalize(settings.InputKey) == -1 ? "" : " " + InputShortcut.Label(settings.InputKey) + " jumps to the next visible text field."));
        void CloseWindow(object sender, CancelEventArgs e)
        {
            if (!closing) { e.Cancel = true; Hide(); return; }
        }
        void Quit(object sender, RoutedEventArgs e)
        {
            closing = true; timer.Stop(); keyboard?.Dispose(); voiceNavigator?.Dispose(); StopAudio(); speaker?.Dispose(); automation.Dispose();
            tray?.Dispose(); outline.Close(); promptPlayer.Close(); Close(); Application.Current.Shutdown();
        }
    }
}
