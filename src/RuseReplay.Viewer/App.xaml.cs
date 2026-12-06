using System.Globalization;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Threading;
using RuseReplay.Core.Localization;
using RuseReplay.Core.Settings;

namespace RuseReplay.Viewer;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        // Language: --lang de|en on the command line, else the saved choice, else the Windows language.
        var args = e.Args.ToList();
        int langArg = args.FindIndex(a => a is "--lang" or "--language" or "--sprache");
        if (langArg >= 0 && langArg + 1 < args.Count)
        {
            if (Loc.TryParse(args[langArg + 1], out var chosen)) Loc.Language = chosen;
            args.RemoveRange(langArg, 2);
        }
        else if (Loc.TryParse(AppSettings.Load().Language, out var saved))
        {
            Loc.Language = saved;
        }

        // WPF formats bound numbers and dates as en-US unless told otherwise.
        FrameworkElement.LanguageProperty.OverrideMetadata(typeof(FrameworkElement),
            new FrameworkPropertyMetadata(XmlLanguage.GetLanguage(Loc.Culture.IetfLanguageTag)));

        DispatcherUnhandledException += OnUnhandledException;
        base.OnStartup(e);

        var window = new MainWindow([.. args]);
        MainWindow = window;
        window.Show();
    }

    private static void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        MessageBox.Show(e.Exception.Message, "R.U.S.E. Replay Viewer", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}
