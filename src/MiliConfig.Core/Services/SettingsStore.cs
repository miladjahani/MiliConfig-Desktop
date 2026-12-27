using System;
using System.IO;
using MiliConfig.Core.Models;
using Newtonsoft.Json;

namespace MiliConfig.Core.Services
{
    public sealed class SettingsStore
    {
        public string DataDirectory { get; }
        public string RuntimeDirectory { get; }
        public string SettingsPath { get; }

        public SettingsStore(string? customDataDir = null)
        {
            DataDirectory = customDataDir ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "MiliConfig-Desktop");
            RuntimeDirectory = Path.Combine(DataDirectory, "runtime");
            SettingsPath = Path.Combine(DataDirectory, "settings.json");
            Directory.CreateDirectory(DataDirectory);
            Directory.CreateDirectory(RuntimeDirectory);
        }

        public AppSettings Load()
        {
            try
            {
                if (!File.Exists(SettingsPath))
                    return new AppSettings();
                var json = File.ReadAllText(SettingsPath);
                return JsonConvert.DeserializeObject<AppSettings>(json) ?? new AppSettings();
            }
            catch
            {
                return new AppSettings();
            }
        }

        public void Save(AppSettings settings)
        {
            Directory.CreateDirectory(DataDirectory);
            var json = JsonConvert.SerializeObject(settings, Formatting.Indented);
            var tmp = SettingsPath + ".tmp";
            File.WriteAllText(tmp, json);
            if (File.Exists(SettingsPath))
                File.Delete(SettingsPath);
            File.Move(tmp, SettingsPath);
        }
    }
}
