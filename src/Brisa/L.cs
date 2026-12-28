using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Xml;

namespace Brisa
{
    internal static class L
    {
        internal static readonly string[] Codes = { "es", "en", "zh", "de", "fr", "pt" };
        internal static readonly string[] Names = { "Español", "English", "简体中文", "Deutsch", "Français", "Português" };
        private static readonly Dictionary<string, string[]> Entries = new Dictionary<string, string[]>(StringComparer.Ordinal);
        private static readonly Dictionary<string, string> Keys = new Dictionary<string, string>(StringComparer.Ordinal);
        public static int Language = 0;
        static L()
        {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("i18n.tsv"))
            using (var reader = new StreamReader(stream))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    var cells = line.Split('\t');
                    if (cells.Length != 6 || Entries.ContainsKey(cells[0])) continue;
                    Keys.Add(cells[0], "loc_" + Keys.Count.ToString(CultureInfo.InvariantCulture));
                    Entries.Add(cells[0], cells);
                }
            }
        }
        public static int CodeIndex(string code)
        {
            int index = Array.IndexOf(Codes, code);
            return index < 0 ? 0 : index;
        }
        public static string At(int language, string key)
        {
            string[] row;
            return key != null && Entries.TryGetValue(key, out row) && !String.IsNullOrEmpty(row[language])
                ? row[language] : (key ?? "");
        }
        public static string T(string key, params object[] args)
        {
            var value = At(Language, key);
            return args.Length == 0 ? value : String.Format(CultureInfo.CurrentCulture, value, args);
        }
        public static string Xaml(string markup)
        {
            var doc = new XmlDocument { PreserveWhitespace = true }; doc.XmlResolver = null; doc.LoadXml(markup);
            foreach (XmlElement element in doc.SelectNodes("//*"))
                foreach (XmlAttribute attribute in element.Attributes)
                {
                    string prop = attribute.LocalName;
                    if (element.LocalName == "Setter" && prop == "Value") prop = element.GetAttribute("Property");
                    if (prop != "Text" && prop != "Content" && prop != "Header" && prop != "ToolTip" &&
                        prop != "AutomationProperties.Name" && prop != "AutomationProperties.HelpText") continue;
                    string key;
                    if (Keys.TryGetValue(attribute.Value, out key)) attribute.Value = "{DynamicResource " + key + "}";
                }
            return doc.OuterXml;
        }
        public static void Apply(ResourceDictionary dictionary)
        {
            foreach (var entry in Keys) dictionary[entry.Value] = At(Language, entry.Key);
        }
    }
}
