using System.ComponentModel;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Markup;
using RuseReplay.Core.Localization;

namespace RuseReplay.Viewer.Localization;

/// <summary>Tells bindings when <see cref="Loc.Language"/> changes.</summary>
public sealed class LanguageSource : INotifyPropertyChanged
{
    public static LanguageSource Instance { get; } = new();

    private LanguageSource() =>
        Loc.Changed += (_, _) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Language)));

    public AppLanguage Language => Loc.Language;

    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>
/// A text in German and English for XAML: <c>Text="{l:T 'Öffnen', 'Open'}"</c>. It follows the
/// language when it is switched while the window is open.
/// </summary>
[MarkupExtensionReturnType(typeof(object))]
public sealed class TExtension : MarkupExtension
{
    public TExtension()
    {
    }

    public TExtension(string de, string en)
    {
        De = de;
        En = en;
    }

    [ConstructorArgument("de")]
    public string De { get; set; } = "";

    [ConstructorArgument("en")]
    public string En { get; set; } = "";

    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        var binding = new Binding(nameof(LanguageSource.Language))
        {
            Source = LanguageSource.Instance,
            Mode = BindingMode.OneWay,
            Converter = new Pick(De, En),
        };
        return binding.ProvideValue(serviceProvider);
    }

    private sealed class Pick(string de, string en) : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            value is AppLanguage.German ? de : en;

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }
}
