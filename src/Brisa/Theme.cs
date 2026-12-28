using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Xml;
using Microsoft.Win32;

namespace Brisa
{
    internal static class Theme
    {
        const string Prefix = "Brisa_theme_";
        static readonly Dictionary<string, string> Dark = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        static readonly string[] Aliases = { "Ink", "Muted", "Teal", "Line" };
        static readonly string[] AliasColors = { "#182F3A", "#627582", "#007A70", "#D4DFE3" };
        static readonly HashSet<string> BrushProperties = new HashSet<string>(StringComparer.Ordinal)
        {
            "Background", "Foreground", "BorderBrush", "Fill", "Stroke", "SelectionBrush", "CaretBrush"
        };

        static Theme()
        {
            const string pairs =
                "FFFFFF:19272E 006E64:086B63 007A70:79DCC9 008377:08756B 068276:7DE0C3 075F58:B4F4E4 " +
                "103E42:E2FAF6 12A293:43BBA7 138477:89DEBD 149788:53BFA6 169588:64D8B9 " +
                "182F3A:F0F6F8 1B4648:DCEDF1 285556:C1DEDE 294751:E2EEF0 299F94:64D8B9 " +
                "337874:A3EAD6 364E5A:C8DBE0 3B6869:B3D0D2 45616B:D1E1E5 48606B:B4C9D2 " +
                "48BCAE:176C62 49646F:B4C8CF 526A74:B8CCD4 536774:BACCD4 5D7580:B5CAD4 " +
                "627582:ACBEC9 7155BA:D3BDFF 71858D:AEC2CB 73868E:A6BBC5 97B7B6:547B80 " +
                "A33E27:FFA990 AC481F:FFC0A1 AE4D30:FFB09A B14128:FFA994 C5DDD9:355650 " +
                "D4DFE3:3C535D DAF1EC:254842 DCE8EA:304650 DFE8EB:344953 DFE9EB:334958 " +
                "E0F1EF:234441 E2EAED:354953 E3ECEF:2C424C E5F5F1:203F3A E5F6F2:173238 " +
                "E6F6F2:23433F E8F2F1:304949 EAF0F2:2B414D EFF3F5:25363F F0EDFC:392C50 " +
                "F5F8F9:111D25 F7FAFA:21313A FCFDFD:19272E";
            foreach (string pair in pairs.Split(' '))
            {
                var p = pair.Split(':');
                Dark.Add("#" + p[0], "#" + p[1]);
            }
        }

        public static bool IsDark(string mode)
        {
            if (String.Equals(mode, "dark", StringComparison.OrdinalIgnoreCase)) return true;
            if (String.Equals(mode, "light", StringComparison.OrdinalIgnoreCase)) return false;
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    return key != null && Object.Equals(key.GetValue("AppsUseLightTheme", 1), 0);
                }
            }
            catch { return false; }
        }

        public static string Xaml(string xml)
        {
            var doc = new XmlDocument { PreserveWhitespace = true };
            doc.XmlResolver = null;
            doc.LoadXml(xml);
            foreach (XmlElement element in doc.SelectNodes("//*"))
            foreach (XmlAttribute attribute in element.Attributes)
            {
                string property = attribute.LocalName;
                if ((element.LocalName == "Setter" || element.LocalName == "Trigger") && property == "Value")
                    property = element.GetAttribute("Property");
                int period = property.LastIndexOf('.');
                if (period >= 0) property = property.Substring(period + 1);
                if (!BrushProperties.Contains(property)) continue;

                string value = attribute.Value;
                foreach (string alias in Aliases)
                {
                    if (value != "{StaticResource " + alias + "}") continue;
                    attribute.Value = "{DynamicResource " + alias + "}";
                    break;
                }
                if (String.Equals(value, "White", StringComparison.OrdinalIgnoreCase)
                    || String.Equals(value, "#FFFFFF", StringComparison.OrdinalIgnoreCase))
                {
                    // White text and strokes on the teal primary button keep their contrast.
                    if (property == "Foreground" || property == "Stroke") continue;
                    value = "#FFFFFF";
                }
                if (Dark.ContainsKey(value))
                    attribute.Value = "{DynamicResource " + Prefix + value.Substring(1).ToUpperInvariant() + "}";
            }
            return doc.OuterXml;
        }

        static SolidColorBrush Brush(string hex)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            return brush;
        }

        public static void Apply(ResourceDictionary resources, string mode)
        {
            bool dark = IsDark(mode);
            foreach (var pair in Dark)
                resources[Prefix + pair.Key.Substring(1)] = Brush(dark ? pair.Value : pair.Key);
            for (int i = 0; i < Aliases.Length; i++)
            {
                string hex = AliasColors[i];
                resources[Aliases[i]] = Brush(dark ? Dark[hex] : hex);
            }
            resources[Prefix + "focus"] = Brush(dark ? "#64D8B9" : "#169588");
            resources[SystemColors.WindowBrushKey] = Brush(dark ? "#19272E" : "#FFFFFF");
            resources[SystemColors.WindowTextBrushKey] = resources["Ink"];
            resources[SystemColors.ControlBrushKey] = Brush(dark ? "#25363F" : "#EFF3F5");
            resources[SystemColors.ControlTextBrushKey] = resources["Ink"];
            resources[SystemColors.MenuBrushKey] = resources[SystemColors.WindowBrushKey];
            resources[SystemColors.MenuTextBrushKey] = resources["Ink"];
            resources[SystemColors.InfoBrushKey] = resources[SystemColors.WindowBrushKey];
            resources[SystemColors.InfoTextBrushKey] = resources["Ink"];
            resources[SystemColors.HighlightBrushKey] = Brush(dark ? "#176C62" : "#08756B");
            resources[SystemColors.HighlightTextBrushKey] = Brush("#FFFFFF");
            resources[SystemColors.ScrollBarBrushKey] = resources["Line"];
            resources[SystemColors.GrayTextBrushKey] = resources["Muted"];
        }
    }
}