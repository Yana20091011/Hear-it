using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Speech.Recognition;
using System.Threading;
using System.Windows.Threading;
using EchoLen.Logic;

namespace EchoLen.Desktop
{
    internal sealed class VoiceNavigator : IDisposable
    {
        readonly Dispatcher ui;
        readonly object gate = new object();
        readonly Queue<Action> waiting = new Queue<Action>();
        Dispatcher worker;
        SpeechRecognitionEngine recognizer;
        bool started, disposed;
        volatile bool enabled;
        long epoch;
        long outputVersion, detectedOutputVersion = -1;
        volatile bool outputActive, detectedDuringOutput;
        DateTime lastCommand = DateTime.MinValue;
        public event Action<string> Status;
        public event Action<string, float, bool> Command;
        public bool Enabled => enabled;
        public void SetOutput(bool active)
        {
            if (outputActive == active) return;
            outputActive = active; Interlocked.Increment(ref outputVersion);
        }

        public VoiceNavigator(Dispatcher ui)
        {
            this.ui = ui;
            var thread = new Thread(() =>
            {
                worker = Dispatcher.CurrentDispatcher;
                lock (gate) { foreach (var action in waiting) worker.BeginInvoke(action); waiting.Clear(); started = true; }
                Dispatcher.Run(); recognizer?.Dispose();
            }) { IsBackground = true, Name = "EchoLen voice commands" };
            thread.SetApartmentState(ApartmentState.STA); thread.Start();
        }
        void Post(Action action)
        {
            lock (gate)
            {
                if (disposed) return;
                if (started) worker.BeginInvoke(action); else waiting.Enqueue(action);
            }
        }
        void Report(string text) => ui.BeginInvoke(new Action(() => { if (!disposed) Status?.Invoke(text); }));
        public static GrammarBuilder BuildGrammar(CultureInfo culture)
        {
            var builder = new GrammarBuilder { Culture = culture };
            builder.Append(new Choices(VoiceCommands.Phrases.ToArray()));
            return builder;
        }
        public void Enable()
        {
            if (disposed || enabled) return;
            enabled = true;
            long version = Interlocked.Increment(ref epoch);
            Report("Starting microphone…");
            Post(() =>
            {
                if (!enabled || epoch != version) return;
                try
                {
                    var info = SpeechRecognitionEngine.InstalledRecognizers()
                        .Where(r => r.Culture.TwoLetterISOLanguageName == "en")
                        .OrderByDescending(r => r.Culture.Name == "en-US").FirstOrDefault();
                    if (info == null) throw new InvalidOperationException("No compatible English speech recognizer is installed. Install English speech recognition in Windows language settings. An English reading voice alone is not enough.");
                    recognizer?.Dispose();
                    var engine = new SpeechRecognitionEngine(info);
                    recognizer = engine;
                    engine.LoadGrammar(new Grammar(BuildGrammar(info.Culture)));
                    engine.SpeechDetected += (s, e) =>
                    {
                        detectedDuringOutput = outputActive;
                        Interlocked.Exchange(ref detectedOutputVersion, Interlocked.Read(ref outputVersion));
                    };
                    engine.SpeechRecognized += (s, e) =>
                    {
                        // Recognition events may arrive after off/on. Reject the old session.
                        if (!enabled || epoch != version) return;
                        string phrase = e.Result.Text; float confidence = e.Result.Confidence;
                        bool overlapped = detectedDuringOutput || outputActive || Interlocked.Read(ref detectedOutputVersion) != Interlocked.Read(ref outputVersion);
                        ui.BeginInvoke(new Action(() =>
                        {
                            if (disposed || !enabled || epoch != version) return;
                            if (!phrase.EndsWith(" stop", StringComparison.OrdinalIgnoreCase) && (DateTime.UtcNow - lastCommand).TotalMilliseconds < 650) return;
                            lastCommand = DateTime.UtcNow;
                            Command?.Invoke(phrase, confidence, overlapped);
                        }));
                    };
                    engine.RecognizeCompleted += (s, e) =>
                    {
                        if (!enabled || epoch != version) return;
                        enabled = false;
                        Report("Microphone stopped" + (e.Error == null ? ". Press F7 to restart." : ": " + e.Error.Message));
                    };
                    engine.SetInputToDefaultAudioDevice();
                    engine.RecognizeAsync(RecognizeMode.Multiple);
                    if (enabled && epoch == version) Report("Listening · Say EchoLen next, previous, open or stop");
                }
                catch (Exception error)
                {
                    if (epoch != version) return;
                    enabled = false; try { recognizer?.Dispose(); } catch { } recognizer = null;
                    Report("Voice unavailable: " + error.Message + " Check your default microphone and allow desktop microphone access in Windows Settings.");
                }
            });
        }
        public void Disable()
        {
            enabled = false; Interlocked.Increment(ref epoch);
            Report("Stopping microphone…");
            Post(() =>
            {
                try
                {
                    if (recognizer != null)
                    {
                        try { recognizer.RecognizeAsyncCancel(); } catch (InvalidOperationException) { }
                        recognizer.Dispose();
                    }
                }
                catch (Exception error) { Report("Voice commands stopped: " + error.Message); }
                finally { recognizer = null; }
                Report("Microphone off · F7 enables voice navigation");
            });
        }
        public void Dispose()
        {
            Disable();
            lock (gate)
            {
                disposed = true;
                if (started) worker.BeginInvokeShutdown(DispatcherPriority.Background);
                else waiting.Enqueue(new Action(() => worker.BeginInvokeShutdown(DispatcherPriority.Background)));
            }
        }
    }
}
