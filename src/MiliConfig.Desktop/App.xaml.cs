using System;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using MiliConfig.Core.Engines;

namespace MiliConfig.Desktop
{
    public partial class App : Application
    {
        private Mutex? _instanceMutex;
        public static EngineManager? SharedEngine { get; set; }

        protected override void OnStartup(StartupEventArgs e)
        {
            bool createdNew;
            _instanceMutex = new Mutex(true, "MiliConfigDesktopSingleInstanceMutex", out createdNew);
            if (!createdNew)
            {
                MessageBox.Show(
                    "MiliConfig Desktop is already running.",
                    "MiliConfig Desktop",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                Shutdown();
                return;
            }

            AppDomain.CurrentDomain.ProcessExit += (_, _) => SharedEngine?.ForceCleanupOnExit();
            AppDomain.CurrentDomain.UnhandledException += (_, _) => SharedEngine?.ForceCleanupOnExit();

            base.OnStartup(e);
        }

        protected override void OnExit(ExitEventArgs e)
        {
            SharedEngine?.ForceCleanupOnExit();
            try { _instanceMutex?.ReleaseMutex(); } catch { }
            try { _instanceMutex?.Dispose(); } catch { }
            base.OnExit(e);
        }

        public static void ApplyTheme(bool dark)
        {
            var res = Current.Resources;
            if (dark)
            {
                SetBrush(res, "BgRoot", "#050806");
                SetBrush(res, "BgSidebar", "#0A0F0C");
                SetBrush(res, "BgCard", "#101814");
                SetBrush(res, "BgCardElevated", "#16211B");
                SetBrush(res, "BgInput", "#0C120F");
                SetBrush(res, "BorderSubtle", "#1E2D24");
                SetBrush(res, "AccentBrush", "#00E676");
                SetBrush(res, "AccentHoverBrush", "#1FF28A");
                SetBrush(res, "AccentSoftBrush", "#183827");
                SetBrush(res, "DangerBrush", "#FF5252");
                SetBrush(res, "DangerSoftBrush", "#2E1416");
                SetBrush(res, "WarnBrush", "#FFB74D");
                SetBrush(res, "TextPrimary", "#F2F7F4");
                SetBrush(res, "TextSecondary", "#93A89C");
                SetBrush(res, "TextOnAccent", "#04150B");
            }
            else
            {
                SetBrush(res, "BgRoot", "#F4F7F5");
                SetBrush(res, "BgSidebar", "#FFFFFF");
                SetBrush(res, "BgCard", "#FFFFFF");
                SetBrush(res, "BgCardElevated", "#EDF3EF");
                SetBrush(res, "BgInput", "#F8FBF9");
                SetBrush(res, "BorderSubtle", "#D5E2DA");
                SetBrush(res, "AccentBrush", "#00A854");
                SetBrush(res, "AccentHoverBrush", "#00C462");
                SetBrush(res, "AccentSoftBrush", "#E1F7EB");
                SetBrush(res, "DangerBrush", "#D32F2F");
                SetBrush(res, "DangerSoftBrush", "#FDECEA");
                SetBrush(res, "WarnBrush", "#E67E22");
                SetBrush(res, "TextPrimary", "#0F1D15");
                SetBrush(res, "TextSecondary", "#52665B");
                SetBrush(res, "TextOnAccent", "#FFFFFF");
            }
        }

        private static void SetBrush(ResourceDictionary res, string key, string hex)
        {
            var color = (Color)ColorConverter.ConvertFromString(hex);
            res[key] = new SolidColorBrush(color);
        }
    }
}
