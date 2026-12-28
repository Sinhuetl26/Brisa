using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Brisa
{
    internal sealed partial class MainWindow
    {
        private Item problem;

        private void SetupProblems()
        {
            Click("DismissProblem", CloseProblem);
            Click("ProblemFolder", delegate {
                if (problem == null) return;
                var dir = new DirectoryInfo(problem.Folder);
                while (dir != null && !dir.Exists) dir = dir.Parent;
                if (dir != null) Explore(dir.FullName, false);
            });
            var access = Find<CheckBox>("Authorized");
            access.Click += delegate { Find<Button>("RetryProblem").IsEnabled = access.IsChecked == true; };
            Click("RetryProblem", delegate {
                var i = problem;
                if (i == null || i.State != "Failed" || !CurrentBatch().Contains(i) || i.Failure == FailureKind.Unavailable) return;
                if (i.Failure == FailureKind.Forbidden)
                {
                    if (i.AccessRetried || access.IsChecked != true) return;
                    i.AccessRetried = true;
                }
                if (resumeNeeded) HoldRestored();
                CloseProblem();
                Enqueue(i);
                SaveQueue();
                Dispatch();
            });
        }

        private void CloseProblem()
        {
            problem = null;
            Find<Border>("Problem").Visibility = Visibility.Collapsed;
            Find<CheckBox>("Authorized").IsChecked = false;
        }

        private static string Diagnostic(string line)
        {
            // yt-dlp often appends the same HTTP exception to its message.
            var m = System.Text.RegularExpressions.Regex.Match(line,
                @"HTTP Error (\d{3}: [^()]+) \(caused by <HTTPError \1>\)$");
            return m.Success ? line.Substring(0,m.Index) + "HTTP Error " + m.Groups[1].Value : line;
        }

        internal void ShowProblem(Item item)
        {
            if (item.State != "Failed") return;
            problem = item;
            bool denied = item.Failure == FailureKind.Forbidden;
            bool local = item.Failure == FailureKind.Local;
            bool unavailable = item.Failure == FailureKind.Unavailable;
            bool limited = denied && item.AccessRetried;
            var retry = Find<Button>("RetryProblem");
            retry.Visibility = ShowIf(!unavailable && !limited);
            retry.IsEnabled = !denied;
            retry.Content = L.T(local ? "Comprobar y reintentar" : "Reintentar");
            Find<Button>("ProblemFolder").Visibility = ShowIf(local);
            var access = Find<CheckBox>("Authorized");
            access.IsChecked = false;
            access.Visibility = ShowIf(denied && !limited);
            access.Content = L.T("Tengo autorización para acceder a este contenido");
            string summary = denied ? L.T("Acceso rechazado") :
                local ? (item.Info == L.T("Error") ? item.StatusText : item.Info) :
                item.Info;
            string hint = denied ? L.T(limited ? "El acceso sigue rechazado. No se reintentará." :
                "Comprueba la disponibilidad y tus permisos. Solo se permite un reintento.") :
                unavailable ? L.T("Se omitió esta pista. La cola continúa.") :
                local ? L.T("Revisa el espacio y los permisos de escritura.") + "  " + item.Folder :
                item.Failure == FailureKind.Transient ? L.T("Comprueba la conexión y vuelve a intentarlo más tarde.") : "";
            Find<TextBlock>("ProblemTitle").Text = summary + " · " + item.DisplayTitle;
            Find<TextBlock>("ProblemHint").Text = hint;
            var technical = Find<TextBox>("Technical");
            technical.Text = String.Join(Environment.NewLine, (String.IsNullOrWhiteSpace(item.RawError) ?
                item.FailureMessage ?? "" : item.RawError).Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries)
                .Select(s=>Diagnostic(s.Trim())).Where(s=>s != summary).Distinct());
            technical.Visibility = ShowIf(technical.Text.Length > 0);
            Find<Border>("Problem").Visibility = Visibility.Visible;
            if (rows.Items.Contains(item)) rows.ScrollIntoView(item);
            Find<Button>("DismissProblem").Focus();
        }
    }
}
