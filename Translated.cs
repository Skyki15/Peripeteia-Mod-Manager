using System;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Markup;

namespace PeripeteiaModManager
{
    /// <summary>A text in a .xaml file that changes with the language: Content="{my:T 'Start game'}"</summary>
    public sealed class TExtension : MarkupExtension
    {
        readonly string english;
        public TExtension(string english) => this.english = english;

        public override object ProvideValue(IServiceProvider services) =>
            new Binding(nameof(Source.Language)) { Source = Source.Only, Converter = Source.Only, ConverterParameter = english, Mode = BindingMode.OneWay }.ProvideValue(services);

        /// <summary>Draws these texts again, after the language has changed.</summary>
        internal static void ShowAgain() => Source.Only.ShowAgain();

        sealed class Source : INotifyPropertyChanged, IValueConverter
        {
            public static readonly Source Only = new Source();
            public string Language => Texts.Now.Name;
            public event PropertyChangedEventHandler PropertyChanged;

            public void ShowAgain() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Language)));
            public object Convert(object value, Type type, object english, CultureInfo culture) => Texts.T((string)english);
            public object ConvertBack(object value, Type type, object english, CultureInfo culture) => throw new NotSupportedException();
        }
    }
}
