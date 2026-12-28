using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Brisa
{
    internal sealed partial class MainWindow
    {
        private bool classic, composing, batchReady, drawing, requested;
        private int batchId;
        private string origin, filter = "all";
        private readonly Reservations reservations = new Reservations();
        private readonly HashSet<Item> stopping = new HashSet<Item>();
        private Item[] visible = new Item[0];
        private ListBox rows;
        private ComboBox batches;

        private static Visibility ShowIf(bool show) { return show ? Visibility.Visible : Visibility.Collapsed; }
        private static string Origin(Item i) { return i.Card.IsPlaylist ? i.Card.Source : ""; }
        private Item[] CurrentBatch() { return items.Where(i => i.Card.Batch == batchId).ToArray(); }

        private void SetupBatchPanel()
        {
            rows = Find<ListBox>("Rows");
            SetupProblems();
            batches = Find<ComboBox>("Batches");
            rows.AddHandler(Button.ClickEvent, new RoutedEventHandler(OnRowAction));
            composing = items.Count == 0;
            batchId = cards.Select(c => c.Batch).DefaultIfEmpty(0).Max();
            batches.SelectionChanged += delegate {
                if (drawing || batches.SelectedIndex < 0) return;
                batchId = (int)((ComboBoxItem)batches.SelectedItem).Tag;
                ChangeFilter("all");
            };
            Click("AddBatch", delegate { composing = true; RefreshBatch(); links.Focus(); });
            Click("SwitchLayout", delegate { UseCards(!classic); });
            Click("ReturnQueue", delegate { composing = false; RefreshBatch(); });
            Click("BatchAction", ActOnBatch);
            Click("BatchFolder", delegate {
                Item first = CurrentBatch().FirstOrDefault();
                if (first != null) Explore(Root(first), false);
            });
            Click("CheckFiles", Recheck);
            Click("ReviewIssue", delegate {
                Item first = visible.FirstOrDefault(i => i.State == "Blocked") ?? visible.FirstOrDefault(Batch.Attention);
                if (first != null) ShowDetails(first);
            });
            var pick = Find<CheckBox>("PickVisible");
            pick.Click += delegate { Pick(visible, pick.IsChecked == true); };
            batchReady = true;
            RefreshBatch();
        }

        internal void UseCards(bool value)
        {
            classic = value;
            list.ItemsSource = classic ? cards : null;
            RefreshBatch();
        }

        private void ResizeComposer()
        {
            links.Height = classic ? 52 : Math.Max(74, View.ActualHeight - 345);
        }

        private static string Root(Item i)
        {
            var parent = i.TrackIndex > 0 ? Directory.GetParent(i.Folder) : null;
            return parent == null ? i.Folder : parent.FullName;
        }

        private void ChangeFilter(string key)
        {
            filter = key;
            origin = null;
            RefreshBatch();
        }

        private void QueueBatchRefresh()
        {
            if (!batchReady || requested || drawing) return;
            requested = true;
            View.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate {
                requested = false;
                RefreshBatch();
            }));
        }

        private void Pick(IEnumerable<Item> source, bool selected)
        {
            foreach (var i in source.Where(Batch.CanPick)) i.Selected = selected;
            ScheduleQueueSave();
            QueueBatchRefresh();
        }

        private static void CheckGroup(CheckBox box, Item[] group)
        {
            int possible = group.Count(Batch.CanPick), selected = group.Count(Batch.Wanted);
            box.IsEnabled = possible > 0;
            box.IsChecked = selected == 0 ? false : selected == possible ? true : (bool?)null;
        }

        private void AddFilter(Item[] data, string key, string title)
        {
            int n = data.Count(i => Batch.Match(i, key));
            if (n == 0 && key != "all" && key != "attention" && filter != key) return;
            var button = new Button { Content = L.T(title) + "  " + n, Padding = new Thickness(8,6,8,6) };
            if (filter == key) button.SetResourceReference(Control.BackgroundProperty, "Brisa_theme_DAF1EC");
            else button.SetResourceReference(Control.ForegroundProperty, "Ink");
            button.Click += delegate { ChangeFilter(key); };
            Find<WrapPanel>("Filters").Children.Add(button);
        }

        private void DrawOrigins(Item[] filtered, bool one)
        {
            var panel = Find<StackPanel>("Origins");
            panel.Children.Clear();
            foreach (var group in filtered.GroupBy(Origin).OrderByDescending(g => g.Count(i => Batch.Attention(i) || !i.Finished)))
            {
                var entries = group.ToArray();
                var line = new DockPanel { Margin = new Thickness(2,2,2,2) };
                if (origin == group.Key) line.SetResourceReference(Panel.BackgroundProperty, "Brisa_theme_DAF1EC");
                var title = entries[0].SourceLabel;
                var box = new CheckBox { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4,0,4,0) };
                CheckGroup(box, entries);
                AutomationProperties.SetName(box, title);
                box.Click += delegate { Pick(entries, box.IsChecked == true); };
                if (box.IsEnabled) line.Children.Add(box);
                int count = entries.Any(Batch.CanPick) ? entries.Count(Batch.Wanted) : entries.Count(i => i.State == "Done");
                var number = new TextBlock { Text = count + "/" + entries.Length, FontSize = 11,
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4,0,3,0) };
                number.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
                DockPanel.SetDock(number, Dock.Right);
                line.Children.Add(number);
                var name = new TextBlock { Text = title, TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 12 };
                var button = new Button { Content = name, ToolTip = title, Padding = new Thickness(3,7,3,7) };
                button.SetResourceReference(Control.ForegroundProperty, "Ink");
                AutomationProperties.SetName(button, title);
                button.Click += delegate { origin = origin == group.Key ? null : group.Key; RefreshBatch(); };
                line.Children.Add(button);
                panel.Children.Add(line);
            }
            Find<TextBlock>("OriginLabel").Visibility = ShowIf(!one);
        }

        private void RefreshBatch()
        {
            if (!batchReady || drawing || closing) return;
            drawing = true;
            try
            {
                if (items.Count == 0) composing = true;
                var ids = cards.Select(c => c.Batch).Distinct().OrderByDescending(id => id).ToArray();
                if (!ids.Contains(batchId) && ids.Length != 0) { batchId = ids[0]; origin = null; filter = "all"; }
                ResizeComposer();
                Find<StackPanel>("Composer").Visibility = ShowIf(classic || composing);
                Find<Border>("Classic").Visibility = ShowIf(classic);
                Find<Grid>("BatchPanel").Visibility = ShowIf(!classic && !composing);
                Find<Button>("ReturnQueue").Visibility = ShowIf(!classic && composing && items.Count > 0);
                Find<Button>("SwitchLayout").Content = L.T(classic ? "Tabla" : "Tarjetas");
                Find<StackPanel>("LimitPanel").Visibility = ShowIf(classic);
                ((ColumnDefinition)View.FindName("LimitColumn")).Width = new GridLength(classic ? .86 : 0, GridUnitType.Star);
                Find<Button>("Download").IsDefault = composing || classic;
                if (classic || composing) return;

                if (!batches.Items.Cast<ComboBoxItem>().Select(b => (int)b.Tag).SequenceEqual(ids))
                {
                    batches.Items.Clear();
                    foreach (int id in ids) batches.Items.Add(new ComboBoxItem { Tag = id });
                }
                foreach (ComboBoxItem b in batches.Items) b.Content = L.T("Lote") + " " + ((int)b.Tag + (ids.Contains(0) ? 1 : 0));
                batches.SelectedIndex = Array.IndexOf(ids, batchId);
                var data = CurrentBatch();
                if (data.Length == 0) return;
                bool reading = data.Any(i => i.InspectPlaylist && !i.Finished);
                bool busy = data.Any(i => i.State == "Active" || i.State == "Queued" && !resumeNeeded);
                var previews = data.Where(i => i.State == "Preview").ToArray();
                if (!reading && previews.Length > 0) MarkShared(previews);
                var filtered = data.Where(i => Batch.Match(i, filter)).ToArray();
                if (origin != null && !filtered.Any(i => Origin(i) == origin)) origin = null;
                var next = filtered.Where(i => origin == null || Origin(i) == origin).ToArray();
                bool one = origin != null || filtered.Select(Origin).Distinct().Take(2).Count() == 1;
                foreach (var i in next) i.SetSingleOrigin(one);
                if (problem != null && (!next.Contains(problem) || problem.State != "Failed")) CloseProblem();
                if (!next.SequenceEqual(visible)) { visible = next; rows.ItemsSource = next; }
                DrawOrigins(filtered, one);
                CheckGroup(Find<CheckBox>("PickVisible"), next);
                Find<WrapPanel>("Filters").Children.Clear();
                AddFilter(data, "all", "Todas");
                AddFilter(data, "waiting", "Pendientes");
                AddFilter(data, "Active", "En curso");
                AddFilter(data, "Done", "Presentes");
                AddFilter(data, "attention", "Atención");
                AddFilter(data, "Failed", "Errores");
                AddFilter(data, "Missing", "Ausentes");
                AddFilter(data, "Blocked", "Sin acceso");
                AddFilter(data, "shared", "Compartidas");
                AddFilter(data, "saved", "Guardadas");
                var issue = next.FirstOrDefault(i => i.State == "Blocked") ?? next.FirstOrDefault(Batch.Attention);
                Find<DockPanel>("WarningBar").Visibility = ShowIf(issue != null);
                Find<Button>("ReviewIssue").Content = L.T(issue != null && issue.State == "Blocked" ? "Comprobar acceso" : "Revisar");
                if (issue != null) Find<TextBlock>("Issue").Text = issue.StatusText + " · " + issue.SourceLabel;
                var first = data[0];
                Find<TextBlock>("BatchTarget").Text = String.Join(" · ", data.Select(i => i.OutputFormat).Distinct()) +
                    "   " + Root(first);
                bool inspect = data.Any(i => i.InspectPlaylist && Batch.Wanted(i));
                int selected = inspect ? data.Count(i => i.InspectPlaylist && Batch.Wanted(i)) : CountJobs(data);
                int shown = inspect ? next.Count(i => i.InspectPlaylist && Batch.Wanted(i)) : CountJobs(next);
                Find<Button>("AddBatch").Content = L.T(previews.Length > 0 ? "Volver a pegar" : "Nuevo lote");
                Find<TextBlock>("SelectionCount").Visibility = ShowIf(busy || selected > 0 || data.Any(Batch.CanPick));
                Find<TextBlock>("SelectionCount").Text = busy ? L.T("{0} en espera", data.Count(i => i.State == "Queued")) : selected == shown ? "" : L.T("{0} en vista · {1} fuera del filtro", shown, selected - shown);
                Find<TextBlock>("Totals").Text = previews.Length > 0 ?
                    L.T("Pistas {0} · Nuevas {1}", data.Length, previews.Count(i => i.FilePath == null && !i.Shared)) :
                    L.T("{0} de {1} presentes", data.Count(i => i.State == "Done"), data.Count(i => i.State != "Skipped"));
                var action = Find<Button>("BatchAction");
                bool end = data.All(i => i.State == "Done" || i.State == "Skipped");
                action.Content = L.T(busy ? "Detener" : end ? "Nuevo lote" : inspect ? "Vista previa" : previews.Length > 0 ? "Descargar" : "Retomar")
                    + (busy || end ? "" : "  " + selected);
                action.IsEnabled = busy || end || selected > 0 && toolsReady && (!reading || resumeNeeded);
                Find<Button>("AddBatch").Visibility = ShowIf(!end);
            }
            finally { drawing = false; }
        }

        internal static void MarkShared(Item[] preview)
        {
            var seen = new HashSet<string>();
            var media = new HashSet<string>();
            // A different playlist position or directory always needs an explicit decision.
            foreach (var i in preview.Where(x => x.FilePath == null).OrderByDescending(x => x.TrackIndex > 0))
            {
                bool sameTarget = !seen.Add(Batch.Target(i));
                bool repeated = !media.Add(Batch.Identity(i));
                if ((sameTarget || repeated && !i.Card.IsPlaylist) && !i.AutoShared && !i.Shared) { i.AutoShared = true; i.Selected = false; }
                if (!repeated && i.AutoShared) { i.AutoShared = false; i.Selected = true; }
                if (i.Shared != repeated) { i.Shared = repeated; i.Refresh(); }
            }
        }

        internal static int CountJobs(IEnumerable<Item> data)
        {
            return data.Where(Batch.Wanted).Select(i => i.InspectPlaylist ? "list:" + i.Url : Batch.Target(i)).Distinct().Count();
        }

        private void Recheck()
        {
            foreach (var i in CurrentBatch())
            {
                if (i.State == "Blocked" || i.State == "Missing" || i.State == "Done") i.CheckFile();
                else if (Batch.Match(i, "saved")) i.RecheckSaved();
            }
            SaveQueue();
            ChangeFilter("all");
        }

        private void ShowDetails(Item item)
        {
            if (item.State == "Failed") { ShowProblem(item); return; }
            string detail = item.DisplayTitle + Environment.NewLine + item.Folder + Environment.NewLine +
                item.AccessibleState + Environment.NewLine + item.Detail;
            if (item.Shared)
                detail += "\n\n" + String.Join("\n", CurrentBatch().Where(i => !i.InspectPlaylist && Batch.Identity(i) == Batch.Identity(item))
                    .Select(i => i.SourceLabel + "  " + i.Folder + "  " + i.Prefix));
            if (item.State == "Blocked" || item.State == "Missing")
            {
                if (MessageBox.Show(View, detail + "\n\n" + L.T("Comprobar archivos") + "?", "Brisa",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes) Recheck();
            }
            else if (item.State == "Done" || item.State == "Skipped" && item.FilePath != null)
            {
                if (MessageBox.Show(View, detail + "\n\n" + L.T("Mostrar en la carpeta") + "?", "Brisa",
                    MessageBoxButton.YesNo) == MessageBoxResult.Yes) Explore(item.FilePath, true);
            }
            else MessageBox.Show(View, detail, "Brisa");
        }

        private void StopBatch(Item[] data)
        {
            foreach (var i in data)
            {
                if (active.Contains(i)) { stopping.Add(i); i.Cancel(); }
                else if (i.State == "Queued") { pending.Remove(i); lookups.Remove(i); i.Hold(); i.Selected = true; }
            }
            SaveQueue();
            Dispatch();
        }

        private void HoldRestored()
        {
            foreach (var i in pending.Concat(lookups).ToArray()) i.Hold();
            pending.Clear(); lookups.Clear(); resumeNeeded = false;
        }

        private void ActOnBatch()
        {
            var data = CurrentBatch();
            if (data.Any(i => active.Contains(i) || i.State == "Queued" && !resumeNeeded))
            {
                StopBatch(data);
                return;
            }
            if (data.All(i => i.State == "Done" || i.State == "Skipped"))
            {
                composing = true; RefreshBatch(); links.Focus(); return;
            }
            if (!toolsReady || preparing || !data.Any(Batch.Wanted)) return;
            var selected = data.Where(Batch.Wanted).ToArray();
            // Metadata is a separate phase. Resuming inspection must not start downloads.
            if (selected.Any(i => i.InspectPlaylist))
            {
                if (resumeNeeded) HoldRestored();
                foreach (var marker in selected.Where(i => i.InspectPlaylist)) Enqueue(marker);
                SaveQueue();
                Dispatch();
                return;
            }
            var pickedKeys = new HashSet<string>(selected.Where(i => !i.InspectPlaylist).Select(Batch.Identity));
            var aliases = data.Where(i => i.AutoShared && !i.Selected && i.State == "Preview" && pickedKeys.Contains(Batch.Identity(i))).ToArray();
            if (aliases.Length > 0 && MessageBox.Show(View, L.T("¿Usar una sola copia para {0} pistas compartidas?", aliases.Length) +
                "\n\n" + L.T("Revisa Compartidas para elegir otras copias."), "Brisa", MessageBoxButton.YesNo,
                MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) { ChangeFilter("shared"); return; }
            var conflicts = selected.Where(i => !i.InspectPlaylist).GroupBy(Batch.Identity)
                .Where(g => g.Select(Batch.Target).Distinct().Count() > 1).ToArray();
            if (conflicts.Length > 0)
            {
                string details = String.Join("\n", conflicts.Take(4).Select(g => g.First().DisplayTitle + "\n" +
                    String.Join("\n", g.Take(3).Select(i => i.Folder + "  " + i.Prefix))));
                if (MessageBox.Show(View, L.T("¿Guardar copias en destinos diferentes?") + "\n\n" + details,
                    "Brisa", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            }
            var running = new HashSet<string>(pending.Concat(active).Where(i => i.Dispatched && !i.InspectPlaylist).Select(Batch.Target));
            if (selected.Any(i => !i.InspectPlaylist && running.Contains(Batch.Target(i))))
            {
                MessageBox.Show(View, L.T("El destino ya está en uso por otro lote."), "Brisa");
                return;
            }
            if (resumeNeeded) HoldRestored();
            var targets = new HashSet<string>();
            foreach (var i in data)
            {
                if (Batch.Wanted(i))
                {
                    if (i.State == "Missing" && (i.CheckFile() || i.State == "Blocked")) continue;
                    if (Batch.Match(i, "saved") && !i.RecheckSaved()) continue;
                    if (i.State == "Preview" && i.FilePath == null && !i.InspectPlaylist)
                    {
                        var prior = FindDownloaded(i.Url, i.Audio, i.Quality, Root(i), i.Card.IsPlaylist ? i.Card.Source : null, i.Prefix);
                        if (prior != null) { i.AsPreview(prior); continue; }
                    }
                    if (!i.InspectPlaylist && !targets.Add(Batch.Target(i))) { i.Shared = true; i.Skip(null); }
                    else Enqueue(i);
                }
                else if (i.State == "Preview") i.Skip(i.FilePath);
            }
            filter = "all"; origin = null;
            SaveQueue();
            Dispatch();
        }
    }
}
