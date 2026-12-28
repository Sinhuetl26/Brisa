using System;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Brisa
{
    internal sealed class UiOptions
    {
        private static readonly string PathName = Path.Combine(Bootstrap.Data, "apariencia-idioma.txt");
        public int Parallel = 10;
        public int Language;
        public string Theme = "system";
        public bool Installed;
        public bool Configured;
        public static UiOptions Load()
        {
            var options = new UiOptions { Language = L.CodeIndex(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName) };
            if (CultureInfo.CurrentUICulture.Name.StartsWith("zh-", StringComparison.OrdinalIgnoreCase))
                options.Language = L.CodeIndex("zh");
            try
            {
                if (File.Exists(PathName))
                {
                    var values = File.ReadAllLines(PathName);
                    if (values.Length == 3)
                    {
                        options.Language = L.CodeIndex(values[0]);
                        options.Theme = values[1] == "dark" || values[1] == "light" ? values[1] : "system";
                        options.Installed = values[2] == "install";
                        options.Configured = true;
                    }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return options;
        }
        public void Save()
        {
            Directory.CreateDirectory(Bootstrap.Data);
            string stage = PathName + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllLines(stage, new[] { L.Codes[Language], Theme, Installed ? "install" : "portable" });
                if (File.Exists(PathName)) File.Replace(stage, PathName, null);
                else File.Move(stage, PathName);
                Configured = true;
            }
            finally { if (File.Exists(stage)) File.Delete(stage); }
        }
    }

    internal sealed class Preferences
    {
        private static readonly string[] ThemeCodes = { "system", "light", "dark" };
        private readonly Window window;
        private readonly StackPanel panel;
        private readonly TextBlock heading, hint, languageLabel, themeLabel, installLabel, note;
        private readonly ComboBox language, theme, install, parallel;
        private readonly TextBlock limitLabel;
        private readonly Button apply, cancel;
        private readonly bool first, offerInstall;
        private bool refreshing;
        public Preferences(Window owner, UiOptions current, bool first, bool offerInstall)
        {
            this.first = first;
            this.offerInstall = offerInstall;
            window = new Window { Owner = owner, Width = 446, SizeToContent = SizeToContent.Height,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.NoResize,
                ShowInTaskbar = false, FontFamily = new FontFamily("Segoe UI"), FontSize = 14 };
            // An owned window is not a logical child of its owner. Copy the Brisa
            // templates here; all palette references resolve against this preview.
            foreach (Type type in new[] { typeof(ComboBox), typeof(ComboBoxItem), typeof(Button) })
            {
                object style = owner.Resources[type];
                if (style is Style) window.Resources[type] = style;
            }
            window.SetResourceReference(Window.BackgroundProperty, SystemColors.WindowBrushKey);
            window.SetResourceReference(Window.ForegroundProperty, SystemColors.WindowTextBrushKey);
            panel = new StackPanel { Margin = new Thickness(24) };
            window.Content = panel;
            heading = new TextBlock { FontSize = 23, FontWeight = FontWeights.SemiBold };
            panel.Children.Add(heading);
            hint = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 2) };
            panel.Children.Add(hint);
            languageLabel = Label(); language = Choice(); language.ItemsSource = L.Names;
            themeLabel = Label(); theme = Choice();
            limitLabel = Label(); parallel = Choice();
            for (int n = 1; n <= 25; n++) parallel.Items.Add(n);
            parallel.SelectedIndex = current.Parallel - 1;
            installLabel = Label(); install = Choice();
            if (!offerInstall) { installLabel.Visibility = Visibility.Collapsed; install.Visibility = Visibility.Collapsed; }
            note = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0),
                Visibility = first ? Visibility.Visible : Visibility.Collapsed };
            panel.Children.Add(note);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 19, 0, 0) };
            panel.Children.Add(actions);
            cancel = new Button { IsCancel = true, Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 8, 0) };
            apply = new Button { IsDefault = true, Padding = new Thickness(15, 6, 15, 6) };
            actions.Children.Add(cancel); actions.Children.Add(apply);
            apply.Click += delegate { window.DialogResult = true; };
            language.SelectedIndex = current.Language;
            theme.ItemsSource = ThemeCodes;
            install.ItemsSource = new[] { "portable", "install" };
            theme.SelectedIndex = Math.Max(0, Array.IndexOf(ThemeCodes, current.Theme));
            install.SelectedIndex = current.Installed ? 1 : 0;
            Refresh(null, null);
            language.SelectionChanged += Refresh;
            theme.SelectionChanged += Refresh;
        }
        private TextBlock Label()
        {
            var label = new TextBlock { FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 4) };
            panel.Children.Add(label); return label;
        }
        private ComboBox Choice()
        {
            var box = new ComboBox { MinHeight = 31, Height = 38 };
            panel.Children.Add(box); return box;
        }
        private void Refresh(object sender, SelectionChangedEventArgs args)
        {
            if (refreshing) return;
            refreshing = true;
            int i = Math.Max(0, language.SelectedIndex), t = Math.Max(0, theme.SelectedIndex),
                s = Math.Max(0, install.SelectedIndex);
            Func<string, string> tr = key => L.At(i, key);
            window.Title = tr(first ? "Bienvenido a Brisa" : "Configuración");
            heading.Text = window.Title;
            hint.Text = tr(first ? "Elige cómo quieres usar Brisa" : offerInstall ? "Idioma, apariencia e instalación" : "Cambiar el idioma y la apariencia");
            limitLabel.Text = tr("Descargas simultáneas");
            System.Windows.Automation.AutomationProperties.SetName(parallel, limitLabel.Text);
            languageLabel.Text = tr("Idioma"); themeLabel.Text = tr("Apariencia"); installLabel.Text = tr("Instalación");
            theme.ItemsSource = new[] { tr("Sistema"), tr("Claro"), tr("Oscuro") };
            theme.SelectedIndex = t;
            install.ItemsSource = new[] { tr("Usar sin instalar"), tr("Instalar para mí") };
            install.SelectedIndex = s;
            note.Text = tr("La primera vez necesitas internet.");
            apply.Content = tr(first ? "Continuar" : "Guardar"); cancel.Content = tr("Cancelar");
            System.Windows.Automation.AutomationProperties.SetName(language, languageLabel.Text);
            System.Windows.Automation.AutomationProperties.SetName(theme, themeLabel.Text);
            System.Windows.Automation.AutomationProperties.SetName(install, installLabel.Text);
            Theme.Apply(window.Resources, ThemeCodes[t]);
            refreshing = false;
        }
        public bool Show(UiOptions options)
        {
            if (window.ShowDialog() != true) return false;
            options.Parallel = 1 + parallel.SelectedIndex;
            options.Language = Math.Max(0, language.SelectedIndex);
            options.Theme = ThemeCodes[Math.Max(0, theme.SelectedIndex)];
            if (offerInstall) options.Installed = install.SelectedIndex == 1;
            return true;
        }
    }
}
