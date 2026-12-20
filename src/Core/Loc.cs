using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Data;
using System.Windows.Markup;

namespace Lumis.Core
{
    public class LanguageInfo
    {
        public string Code { get; set; }
        public string NativeName { get; set; }
        public bool RightToLeft { get; set; }
        public override string ToString() => NativeName;
    }

    /// <summary>All UI text. Language files are embedded JSON (Lang\xx.json); English is the fallback for missing keys.</summary>
    public sealed class Loc : INotifyPropertyChanged
    {
        public static readonly Loc I = new Loc();
        public event PropertyChangedEventHandler PropertyChanged;
        public event Action Changed;

        public static readonly LanguageInfo[] Languages =
        {
            new LanguageInfo { Code = "en", NativeName = "English" },
            new LanguageInfo { Code = "de", NativeName = "Deutsch" },
            new LanguageInfo { Code = "fr", NativeName = "Français" },
            new LanguageInfo { Code = "es", NativeName = "Español" },
            new LanguageInfo { Code = "it", NativeName = "Italiano" },
            new LanguageInfo { Code = "pt-BR", NativeName = "Português (Brasil)" },
            new LanguageInfo { Code = "nl", NativeName = "Nederlands" },
            new LanguageInfo { Code = "pl", NativeName = "Polski" },
            new LanguageInfo { Code = "cs", NativeName = "Čeština" },
            new LanguageInfo { Code = "sv", NativeName = "Svenska" },
            new LanguageInfo { Code = "tr", NativeName = "Türkçe" },
            new LanguageInfo { Code = "ru", NativeName = "Русский" },
            new LanguageInfo { Code = "uk", NativeName = "Українська" },
            new LanguageInfo { Code = "ar", NativeName = "العربية", RightToLeft = true },
            new LanguageInfo { Code = "hi", NativeName = "हिन्दी" },
            new LanguageInfo { Code = "ja", NativeName = "日本語" },
            new LanguageInfo { Code = "ko", NativeName = "한국어" },
            new LanguageInfo { Code = "zh-CN", NativeName = "简体中文" },
            new LanguageInfo { Code = "zh-TW", NativeName = "繁體中文" },
        };

        Dictionary<string, string> _en = new Dictionary<string, string>();
        Dictionary<string, string> _cur = new Dictionary<string, string>();
        public string Code { get; private set; } = "en";
        public LanguageInfo Current => Languages.FirstOrDefault(l => l.Code == Code) ?? Languages[0];

        Loc() { _en = Load("en") ?? new Dictionary<string, string>(); _cur = _en; }

        static Dictionary<string, string> Load(string code)
        {
            try
            {
                using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Lang." + code + ".json"))
                {
                    if (s == null) return null;
                    using (var r = new StreamReader(s, Encoding.UTF8))
                        return Json.Parse<Dictionary<string, string>>(r.ReadToEnd());
                }
            }
            catch { return null; }
        }

        public static string SystemLanguage()
        {
            var ui = CultureInfo.CurrentUICulture;
            var exact = Languages.FirstOrDefault(l => string.Equals(l.Code, ui.Name, StringComparison.OrdinalIgnoreCase));
            if (exact != null) return exact.Code;
            if (ui.TwoLetterISOLanguageName == "zh") return ui.Name.Contains("TW") || ui.Name.Contains("HK") || ui.Name.Contains("Hant") ? "zh-TW" : "zh-CN";
            if (ui.TwoLetterISOLanguageName == "pt") return "pt-BR";
            var two = Languages.FirstOrDefault(l => l.Code == ui.TwoLetterISOLanguageName);
            return two?.Code ?? "en";
        }

        public void SetLanguage(string code)
        {
            var info = Languages.FirstOrDefault(l => l.Code == code) ?? Languages[0];
            Code = info.Code;
            _cur = info.Code == "en" ? _en : (Load(info.Code) ?? _en);
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
            Changed?.Invoke();
        }

        public string this[string key]
        {
            get
            {
                if (key == null) return "";
                if (_cur.TryGetValue(key, out var v) && !string.IsNullOrEmpty(v)) return v;
                if (_en.TryGetValue(key, out var e)) return e;
                return key;
            }
        }

        public static string T(string key) => I[key];
        public static string F(string key, params object[] args)
        {
            try { return string.Format(I[key], args); } catch { return I[key]; }
        }

        /// <summary>Turns any exception into a message in the user's language.</summary>
        public static string Error(Exception ex)
        {
            while (ex is AggregateException ae && ae.InnerException != null) ex = ae.InnerException;
            if (ex is System.Reflection.TargetInvocationException tie && tie.InnerException != null) ex = tie.InnerException;
            if (ex is UserException ue) return F(ue.Key, ue.Args);
            if (ex is UnauthorizedAccessException) return T("err_access");
            if (ex is System.Net.Http.HttpRequestException || ex is System.Net.WebException || ex is System.Threading.Tasks.TaskCanceledException) return F("err_network", ex.Message);
            return F("err_generic", ex.Message);
        }
    }

    /// <summary>XAML: Text="{l:T key}" - updates live when the language changes.</summary>
    [MarkupExtensionReturnType(typeof(string))]
    public class T : MarkupExtension
    {
        public string Key { get; set; }
        public T() { }
        public T(string key) { Key = key; }

        public override object ProvideValue(IServiceProvider serviceProvider)
        {
            var b = new Binding("[" + Key + "]") { Source = Loc.I, Mode = BindingMode.OneWay };
            return b.ProvideValue(serviceProvider);
        }
    }
}
