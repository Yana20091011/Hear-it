using System;
using System.Collections.Generic;
using System.Linq;
using System.Speech.Synthesis;
using System.Threading;
using System.Windows.Threading;

namespace EchoLen.Desktop
{
    public sealed class VoiceChoice
    {
        public string Name { get; set; }
        public string Language { get; set; }
    }
    internal sealed class Speaker : IDisposable
    {
        readonly Thread thread;
        readonly object gate = new object();
        readonly Queue<Action> waiting = new Queue<Action>();
        readonly Dispatcher ui;
        Dispatcher dispatcher;
        SpeechSynthesizer synth;
        readonly Dictionary<Prompt, Action<bool>> completions = new Dictionary<Prompt, Action<bool>>();
        Exception failure;
        bool disposed;
        bool started;
        public event Action<string> Error;
        public Speaker(Dispatcher ui)
        {
            this.ui = ui;
            thread = new Thread(() =>
            {
                dispatcher = Dispatcher.CurrentDispatcher;
                try
                {
                    synth = new SpeechSynthesizer();
                    synth.SetOutputToDefaultAudioDevice();
                    synth.SpeakCompleted += (sender, args) =>
                    {
                        Action<bool> done;
                        if (completions.TryGetValue(args.Prompt, out done))
                        {
                            completions.Remove(args.Prompt);
                            ui.BeginInvoke(new Action(() => done(!args.Cancelled && args.Error == null)));
                        }
                    };
                }
                catch (Exception e) { failure = e; }
                lock (gate) { foreach (var action in waiting) dispatcher.BeginInvoke(action); waiting.Clear(); started = true; }
                Dispatcher.Run();
                synth?.Dispose();
            }) { IsBackground = true, Name = "EchoLen speech" };
            thread.SetApartmentState(ApartmentState.STA); thread.Start();
        }
        void Post(Action action)
        {
            Action guarded = () =>
            {
                if (disposed) return;
                try { if (failure != null) throw failure; action(); }
                catch (Exception e) { ui.BeginInvoke(new Action(() => Error?.Invoke(e.Message))); }
            };
            lock (gate)
            {
                if (disposed) return;
                if (!started) waiting.Enqueue(guarded);
                else dispatcher.BeginInvoke(guarded);
            }
        }
        public void Voices(Action<List<VoiceChoice>> done) => Post(() =>
        {
            var list = synth.GetInstalledVoices().Where(v => v.Enabled)
                .Select(v => new VoiceChoice { Name = v.VoiceInfo.Name, Language = v.VoiceInfo.Culture.TwoLetterISOLanguageName }).ToList();
            ui.BeginInvoke(new Action(() => done(list)));
        });
        public void Speak(string text, Settings settings, Action<bool> done)
        {
            // Copy settings before crossing threads.
            string voice = settings.Voice; bool english = settings.EnglishOnly; int rate = settings.Rate;
            Post(() =>
            {
                synth.SpeakAsyncCancelAll();
                var choices = synth.GetInstalledVoices().Where(v => v.Enabled && (!english || v.VoiceInfo.Culture.TwoLetterISOLanguageName == "en")).ToList();
                var choice = choices.FirstOrDefault(v => v.VoiceInfo.Name == voice) ?? choices.FirstOrDefault();
                if (choice == null)
                {
                    ui.BeginInvoke(new Action(() => { done(false); Error?.Invoke("No English voice installed. Add an English speech voice in Windows Settings."); }));
                    return;
                }
                synth.SelectVoice(choice.VoiceInfo.Name); synth.Rate = Math.Max(-4, Math.Min(4, rate));
                var prompt = new Prompt(text); completions[prompt] = done;
                try { synth.SpeakAsync(prompt); }
                catch { completions.Remove(prompt); ui.BeginInvoke(new Action(() => done(false))); throw; }
            });
        }
        public void Stop() => Post(() => synth.SpeakAsyncCancelAll());
        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (dispatcher != null) dispatcher.BeginInvokeShutdown(DispatcherPriority.Send);
        }
    }
}
