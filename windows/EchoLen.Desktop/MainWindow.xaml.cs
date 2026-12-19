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
        readonly Automation automation = new Automation();
        readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        readonly Outline outline = new Outline();
        readonly MediaPlayer promptPlayer = new MediaPlayer();
        readonly bool background;
        Speaker speaker;
        Native.Keyboard keyboard;
        Forms.NotifyIcon tray;
        Target selected;
        List<Target> items = new List<Target>();
        List<VoiceChoice> voices = new List<VoiceChoice>();
        IntPtr targetWindow, lastExternalWindow;
        Native.Point lastPoint;
        DateTime movedAt = DateTime.UtcNow;
        bool hover = true, navigating, initialized, closing, querying, pointRead, speaking, holdHover;
        bool readingPassage;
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
            EnglishBox.IsChecked = settings.EnglishOnly; HistoryBox.IsChecked = settings.AvoidRepeat;
            AlexBox.IsChecked = settings.AlexPrompts; UnitList.SelectedIndex = settings.OneLine ? 1 : 0;
            RateSlider.Value = settings.Rate; StartupBox.IsChecked = Settings.AutoStart;
            speaker = new Speaker(Dispatcher);
            speaker.Error += message => { speaking = false; history.Cancel(); StatusText.Text = message; };
            speaker.Voices(list => { voices = list; RefreshVoices(); });
            promptPlayer.MediaEnded += (s, a) => speaking = false;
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
            Say("EchoLen is ready. Point and pause to hear an item. Press F8 for keyboard navigation. Press Escape to pause the reader. Press F6 for settings.");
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
            if (key == 0x75 || key == 0x77 || key == 0x78 || key == 0x79) return true; // F6, F8, F9, F10.
            if (key == 0x1b) return hover || navigating;
            if (Native.OwnWindow(Native.GetForegroundWindow())) return false; // Settings retain normal keyboard controls.
            return navigating && (key >= 0x25 && key <= 0x28 || key == 0x0d);
        }
        void HandleKey(int key)
        {
            if (closing) return;
            switch (key)
            {
                case 0x75: ShowPanel(); return;
                case 0x77: ToggleKeyboard(null, null); return;
                case 0x78: StopVoice(null, null); return;
                case 0x79: Repeat(null, null); return;
                case 0x1b: Pause(); return;
                case 0x0d: if (navigating) ActivateSelected(); return;
            }
            if (navigating) Move(key == 0x25 ? "Left" : key == 0x26 ? "Up" : key == 0x27 ? "Right" : "Down");
        }
        async void Tick(object sender, EventArgs e)
        {
            if (!initialized || closing) return;
            IntPtr active = Native.GetForegroundWindow();
            if (active != IntPtr.Zero && !Native.OwnWindow(active))
            {
                lastExternalWindow = active;
                if (navigating && targetWindow != active)
                { generation++; targetWindow = active; selected = null; items.Clear(); outline.Hide(); StopAudio(); }
            }
            Native.Point point; if (!Native.GetCursorPos(out point)) return;
            if (Math.Abs(point.X - lastPoint.X) > 5 || Math.Abs(point.Y - lastPoint.Y) > 5)
            { lastPoint = point; movedAt = DateTime.UtcNow; pointRead = false; holdHover = false; if (readingPassage) StopAudio(); }
            if (!hover || navigating || querying || pointRead || holdHover || speaking || (DateTime.UtcNow - movedAt).TotalMilliseconds < 600) return;
            pointRead = true; querying = true;
            long version = generation;
            outline.Hide();
            try
            {
                var target = await WithTimeout(automation.AtPoint(point, settings.OneLine));
                Native.Point now; Native.GetCursorPos(out now);
                if (version != generation || navigating || !hover || Math.Abs(now.X - point.X) > 5 || Math.Abs(now.Y - point.Y) > 5) return;
                if (target == null) return;
                selected = target; outline.Mark(target); ReadSelected(false);
            }
            catch (Exception error) { StatusText.Text = ReadableError(error); }
            finally { querying = false; }
        }
        async Task<T> WithTimeout<T>(Task<T> work)
        {
            if (await Task.WhenAny(work, Task.Delay(2600)) != work)
            {
                // Observe eventual provider failure without allowing a late result to change the UI.
                work.ContinueWith(t => { var ignored = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
                throw new TimeoutException("This application is not responding to the reader. You can still pause or quit EchoLen.");
            }
            return await work;
        }
        static string ReadableError(Exception error) => error is System.Windows.Automation.ElementNotAvailableException
            ? "The page changed. Use an arrow key to select again." : error.Message;
        async void Move(string direction)
        {
            if (querying) { System.Media.SystemSounds.Beep.Play(); return; }
            var active = Native.GetForegroundWindow();
            if (Native.OwnWindow(active)) return;
            if (targetWindow != active) { generation++; targetWindow = active; selected = null; }
            long version = generation; querying = true;
            try
            {
                items = await WithTimeout(automation.Snapshot(targetWindow));
                if (version != generation || !navigating) return;
                var origin = items.FirstOrDefault(t => t.Id == selected?.Id) ?? selected;
                var next = Navigation.Next(items, origin, direction);
                if (next == null)
                {
                    if (items.Count == 0) Prompt("empty", "No readable text found.");
                    else { System.Media.SystemSounds.Beep.Play(); StatusText.Text = "No further item in that direction. Try another arrow, Tab, or scroll."; }
                    return;
                }
                selected = next; outline.Mark(next); ReadSelected(false); RefreshStatus();
            }
            catch (Exception error) { StatusText.Text = ReadableError(error); }
            finally { querying = false; }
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
                speaking = false; readingPassage = false; history.Finish(ticket, complete);
            });
        }
        async void ActivateSelected()
        {
            if (selected == null) { Say("Use an arrow key to select an item first."); return; }
            if (querying) { System.Media.SystemSounds.Beep.Play(); return; }
            if (Native.GetForegroundWindow() != targetWindow) { selected = null; Say("The window changed. Select the item again."); return; }
            querying = true; long version = generation;
            StopAudio();
            try
            {
                var result = await WithTimeout(automation.Activate(selected));
                if (version != generation) return;
                if (result.Success)
                {
                    outline.Hide(); selected = null; items.Clear();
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
            catch (Exception error) { Say("Could not activate this item. " + ReadableError(error)); }
            finally { querying = false; }
        }
        void StopAudio()
        {
            voiceGeneration++; history.Cancel(); speaking = false; readingPassage = false;
            promptPlayer.Stop(); speaker?.Stop();
        }
        void Say(string text)
        {
            StopAudio(); stateMessage = text; speaking = true;
            long request = ++voiceGeneration;
            speaker?.Speak(text, settings, complete => { if (voiceGeneration == request) speaking = false; });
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
        void Pause()
        {
            generation++; navigating = hover = false; selected = null; items.Clear();
            history.Clear(); StopAudio(); outline.Hide(); RefreshStatus();
            Say("Reader paused. Your keys and mouse work normally. Press F8 to resume keyboard reading.");
        }
        void ToggleHover(object sender, RoutedEventArgs e)
        {
            generation++; hover = !hover; navigating = false; selected = null;
            history.Clear(); StopAudio(); outline.Hide(); pointRead = false; holdHover = true; RefreshStatus();
            Say(hover ? "Point to read is on. Move the pointer and pause to hear an item. Clicks work normally." : "Point to read is off.");
        }
        void ToggleKeyboard(object sender, RoutedEventArgs e)
        {
            if (navigating) { Pause(); return; }
            generation++; navigating = true; hover = false; selected = null; items.Clear();
            history.Clear(); outline.Hide();
            var active = Native.GetForegroundWindow();
            targetWindow = Native.OwnWindow(active) ? lastExternalWindow : active;
            if (Native.OwnWindow(active))
            {
                if (targetWindow != IntPtr.Zero) Native.SetForegroundWindow(targetWindow);
                else { Hide(); targetWindow = Native.GetForegroundWindow(); }
            }
            RefreshStatus();
            Say("Keyboard reading is on. Use the arrows to choose an item. Press Enter to activate. F10 repeats. Escape exits. Press Enter on a text field to type.");
        }
        void StopVoice(object sender, RoutedEventArgs e) { StopAudio(); holdHover = true; RefreshStatus(); }
        void Repeat(object sender, RoutedEventArgs e)
        {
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
        void UnitChanged(object sender, SelectionChangedEventArgs e)
        { if (initialized) { settings.OneLine = UnitList.SelectedIndex == 1; pointRead = false; Save(); } }
        void SaveOptions(object sender, RoutedEventArgs e)
        {
            if (!initialized) return;
            settings.EnglishOnly = EnglishBox.IsChecked == true; settings.AvoidRepeat = HistoryBox.IsChecked == true;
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
        void Help(object sender, RoutedEventArgs e) => Say("Point and pause to hear an item. Mouse clicks work normally. F8 starts keyboard reading. Arrows choose an item, Enter activates it, and Escape pauses the reader. F9 stops speech. F10 repeats. F6 opens settings. Press Enter on a text field to type. Windows shortcuts and screenshots work normally.");
        void CloseWindow(object sender, CancelEventArgs e)
        {
            if (!closing) { e.Cancel = true; Hide(); return; }
        }
        void Quit(object sender, RoutedEventArgs e)
        {
            closing = true; timer.Stop(); keyboard?.Dispose(); StopAudio(); speaker?.Dispose(); automation.Dispose();
            tray?.Dispose(); outline.Close(); promptPlayer.Close(); Close(); Application.Current.Shutdown();
        }
    }
}
