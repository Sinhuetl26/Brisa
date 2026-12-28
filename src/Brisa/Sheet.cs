using System;
using System.Linq;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Automation;
using System.Windows.Input;

namespace Brisa
{
    internal sealed partial class MainWindow
    {
        // A modal owner prevents a stale confirmation from acting on a different selection.
        private sealed class Sheet
        {
            internal readonly Window Window;
            private readonly StackPanel body = new StackPanel();
            private readonly WrapPanel actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
            private readonly Button dismiss;
            private Action result;

            internal Sheet(Window owner, string title, bool confirm = false)
            {
                Window = new Window { Owner = owner, WindowStyle = WindowStyle.None,
                    WindowStartupLocation = owner == null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
                    ShowInTaskbar = false, ResizeMode = ResizeMode.NoResize, Width = 494,
                    SizeToContent = SizeToContent.Height, FontFamily = new FontFamily("Segoe UI"),
                    FontSize = 14, Title = title, Name = "BrisaSheet" };
                if (owner != null)
                    foreach (var key in owner.Resources.Keys)
                        Window.Resources[key] = owner.Resources[key];
                else Theme.Apply(Window.Resources,"system");
                Window.SetResourceReference(Control.BackgroundProperty,SystemColors.WindowBrushKey);
                Window.SetResourceReference(Control.ForegroundProperty,"Ink");
                var frame = new Border { BorderThickness = new Thickness(1), Padding = new Thickness(22,18,22,14) };
                frame.SetResourceReference(Border.BorderBrushProperty,"Line");
                var layout = new DockPanel();
                frame.Child = layout;
                Window.Content = frame;
                var heading = new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap, MaxHeight=75, FontSize = 18, FontWeight = FontWeights.SemiBold,
                    TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = title, Margin = new Thickness(0,0,0,12) };
                DockPanel.SetDock(heading,Dock.Top);
                layout.Children.Add(heading);
                DockPanel.SetDock(actions,Dock.Bottom);
                actions.Margin = new Thickness(0,14,0,0);
                layout.Children.Add(actions);
                layout.Children.Add(new ScrollViewer { Content=body, MaxHeight=Math.Min(350,SystemParameters.WorkArea.Height-205), VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled });
                dismiss = Add(confirm ? "Cancelar" : "Cerrar", null);
                dismiss.Name="DismissSheet";
                dismiss.IsCancel=true;
                Window.Loaded += delegate { dismiss.Focus(); };
            }

            internal void Field(string key, string value)
            {
                if (String.IsNullOrWhiteSpace(value)) return;
                if (!String.IsNullOrEmpty(key))
                {
                    var label = new TextBlock { Text=L.T(key), FontSize=12, Margin=new Thickness(0,5,0,1) };
                    label.SetResourceReference(TextBlock.ForegroundProperty,"Muted");
                    body.Children.Add(label);
                }
                var text = new TextBox { Text=value, IsReadOnly=true, TextWrapping=TextWrapping.Wrap, Background=Brushes.Transparent,
                    BorderThickness=new Thickness(0), Padding=new Thickness(0,2,0,5) };
                text.SetResourceReference(Control.ForegroundProperty,"Ink");
                AutomationProperties.SetName(text, String.IsNullOrEmpty(key) ? value : L.T(key));
                body.Children.Add(text);
            }

            internal Button Add(string label, Action action)
            {
                var b = new Button { Content=L.T(label), Margin=new Thickness(4,4,0,0), Padding=new Thickness(11,7,11,7) };
                b.Click += delegate { result=action; Window.DialogResult=action!=null; };
                actions.Children.Add(b);
                return b;
            }

            internal void Show()
            {
                if (Window.ShowDialog()==true && result!=null) result();
            }
        }

        private static void StartupError(string error)
        {
            var sheet = new Sheet(null,"Brisa");
            sheet.Field("",error);
            sheet.Show();
        }

        private bool Ask(string title, string detail, string action)
        {
            bool accepted=false;
            var sheet = new Sheet(View,title,true);
            sheet.Field("",detail);
            var button=sheet.Add(action,delegate { accepted=true; });
            button.Name="ConfirmSheet";
            button.Background=(Brush)View.Resources["Teal"];
            button.SetResourceReference(Control.ForegroundProperty,SystemColors.WindowBrushKey);
            sheet.Show();
            return accepted;
        }

        private void ConfirmRemoval(Item[] snapshot, bool global = false)
        {
            if (snapshot.Length==0) return;
            string title=snapshot.Length==1 ? L.T("Quitar pista de la cola") : L.T("Quitar {0} de la cola",snapshot.Length);
            if (!Ask(title, (global ? L.T("Todos los lotes") + "\n" : "") + (snapshot.Length==1 ? snapshot[0].DisplayTitle+"\n\n" : "")+
                L.T("Los archivos se conservan."), L.T("Quitar"))) return;
            foreach(var item in snapshot) RemoveTrack(item,false);
            FinishRemoval();
        }

        private void InspectTrack(Item item)
        {
            var sheet = new Sheet(View,item.DisplayTitle);
            sheet.Field("",item.AccessibleState+"  ·  "+item.OutputFormat+"  ·  "+item.SourceLabel);
            if (!String.IsNullOrEmpty(item.FilePath) && Path.GetFileNameWithoutExtension(item.FilePath)!=item.DisplayTitle)
                sheet.Field("Archivo local",Path.GetFileName(item.FilePath));
            sheet.Field("Carpeta",String.IsNullOrEmpty(item.FilePath) ? item.Folder : Path.GetDirectoryName(item.FilePath));
            sheet.Field("Enlaces",item.Url);
            if (item.Shared)
                sheet.Field("Compartidas",String.Join("\n", CurrentBatch().Where(i=>i!=item && !i.InspectPlaylist && Batch.Identity(i)==Batch.Identity(item))
                    .Select(i=>i.SourceLabel+"  "+i.Folder+"  "+i.Prefix)));
            if (item.State=="Blocked" || item.State=="Missing") sheet.Add("Comprobar archivos",Recheck);
            else if (item.FilePath!=null) sheet.Add("Mostrar en la carpeta",delegate { Explore(item.FilePath,true); });
            else if (item.State=="Active" || item.State=="Queued")
                sheet.Add("Cancelar",delegate { if (!item.Finished) { CancelItem(item); Dispatch(); } });
            sheet.Show();
        }

        private void SourceActions(string key)
        {
            var set = CurrentBatch().Where(i=>Origin(i)==key).ToArray();
            if (set.Length==0) return;
            var sheet = new Sheet(View,set[0].SourceLabel);
            sheet.Field("Carpeta",set[0].Folder);
            if (set[0].Card.IsPlaylist) sheet.Field("Enlaces",set[0].Card.Source);
            if (set.Any(i=>i.State=="Preview" && i.Selected))
                sheet.Add("Descargar selección",delegate { RunSelection(set.Where(i=>i.State=="Preview").ToArray()); });
            if (set.Any(i=>i.State=="Active" || i.State=="Queued"))
                sheet.Add("Cancelar lista",delegate {
                    foreach (var i in set.Where(i=>i.State=="Active" || i.State=="Queued")) CancelItem(i);
                    Dispatch();
                });
            if (set.Any(i=>i.State=="Failed" && i.Failure==FailureKind.Transient))
                sheet.Add("Reintentar errores temporales",delegate {
                    if (resumeNeeded) HoldRestored();
                    foreach(var i in set.Where(i=>i.State=="Failed" && i.Failure==FailureKind.Transient)) Enqueue(i);
                    Dispatch();
                });
            sheet.Add("Quitar de la cola",delegate { ConfirmRemoval(set); });
            sheet.Show();
        }
    }
}
