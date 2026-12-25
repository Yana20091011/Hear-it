using System;
using System.IO;
using System.Runtime.Serialization.Json;
using Microsoft.Win32;

namespace EchoLen.Desktop
{
    public sealed class Settings
    {
        public bool EnglishOnly { get; set; } = true;
        public bool AvoidRepeat { get; set; } = true;
        public bool AlexPrompts { get; set; } = true;
        public bool ReadAssetNames { get; set; }
        public bool RecognizePixels { get; set; }
        public bool OneLine { get; set; } = true;
        public int Rate { get; set; }
        public int InputKey { get; set; }
        public bool WelcomeSeen { get; set; }
        public string Voice { get; set; }
        static string PathName => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EchoLen", "desktop-settings.json");
        public static Settings Load()
        {
            try { using (var file = File.OpenRead(PathName)) return (Settings)new DataContractJsonSerializer(typeof(Settings)).ReadObject(file) ?? new Settings(); }
            catch { return new Settings(); }
        }
        public void Save()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(PathName));
            using (var file = File.Create(PathName)) new DataContractJsonSerializer(typeof(Settings)).WriteObject(file, this);
        }
        public static bool AutoStart
        {
            get { using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run")) return key?.GetValue("EchoLen") != null; }
            set
            {
                using (var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
                {
                    if (value) key.SetValue("EchoLen", "\"" + System.Reflection.Assembly.GetExecutingAssembly().Location + "\" --background");
                    else key.DeleteValue("EchoLen", false);
                }
            }
        }
    }
}
