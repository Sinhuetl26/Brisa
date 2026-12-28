using System;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Brisa;

internal static class BatchTest
{
    static void Assert(bool ok, string name) { if (!ok) throw new Exception(name); }
    static readonly string dir = Path.Combine(Path.GetTempPath(), "Brisa-Lote-" + Guid.NewGuid().ToString("N"));
    static Window view;
    static string Tool(string name, string args)
    {
        string exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Brisa","tools",name+".exe");
        using(var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe,args)
            { UseShellExecute=false, CreateNoWindow=true, RedirectStandardOutput=true }))
        {
            string result=p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            Assert(p.ExitCode==0,name);
            return result.Trim();
        }
    }

    static void CheckTrack()
    {
        foreach(int version in new[]{3,4})
        {
            string path=Path.Combine(dir,"clip"+version+".mp3");
            string quoted="\""+path+"\"";
            Tool("ffmpeg","-v error -nostdin -f lavfi -i sine=frequency=440:duration=1 -id3v2_version "+version+
                " -metadata track=9 -metadata title=Test -metadata comment=Fixture "+quoted);
            string packets="-v error -show_packets -show_data_hash sha256 -show_entries packet=data_hash -of csv=p=0 "+quoted;
            string before=Tool("ffprobe",packets);
            var stamp=File.GetLastWriteTimeUtc(path);
            foreach(int total in new[]{23,0})
            {
                Mp3Track.WriteStaged(path,4,total,CancellationToken.None);
                string tags=Tool("ffprobe","-v error -show_entries format_tags=track,title,comment -of default=nw=1 "+quoted);
                Assert(tags.Split('\r','\n').Contains("TAG:track="+(total==0?"4":"4/23")) &&
                    tags.Contains("TAG:title=Test") && tags.Contains("TAG:comment=Fixture"),tags);
                Assert(File.GetLastWriteTimeUtc(path)==stamp && before.Length>0 && Tool("ffprobe",packets)==before,"audio or timestamp");
                Console.WriteLine("OK ID3v2."+version+" audio + timestamp "+tags.Replace("\n"," "));
            }
        }
    }

    static void Render(string name, double scale = 2) { Capture(view,name,scale); }
    static void Capture(Window view,string name,double scale)
    {
        view.UpdateLayout();
        view.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate {}));
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(view.ActualWidth * scale), (int)Math.Ceiling(view.ActualHeight * scale), 96*scale,96*scale,PixelFormats.Pbgra32);
        bitmap.Render(view);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var f = File.Create(Path.Combine(Environment.CurrentDirectory, name + ".png"))) encoder.Save(f);
    }
    static void CheckSheets(MainWindow app, Item row, string mode)
    {
        var rows=(ListBox)view.FindName("Rows");
        Action<string> capture=label=>view.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate {
            var dialog=view.OwnedWindows.Cast<Window>().Single(w=>w.Name=="BrisaSheet");
            Capture(dialog,label+"-"+mode,1);
            dialog.Close();
        }));
        foreach(var key in new[]{"Details","RemoveTrack"})
        {
            rows.ScrollIntoView(row); rows.UpdateLayout();
            var container=(ListBoxItem)rows.ItemContainerGenerator.ContainerFromItem(row);
            var presenter=FindChild<ContentPresenter>(container);
            var button=(Button)rows.ItemTemplate.FindName(key,presenter);
            Assert(button.IsVisible,key);
            capture(key);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,button));
            Assert(app.Snapshot().Contains(row),"dismiss must preserve row");
        }
    }
    static T FindChild<T>(DependencyObject parent) where T:DependencyObject
    {
        if(parent is T) return (T)parent;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++)
        {
            var found=FindChild<T>(VisualTreeHelper.GetChild(parent,i));
            if(found!=null) return found;
        }
        return null;
    }

    static void Click(string name)
    {
        var button = (Button)view.FindName(name);
        Assert(button.IsEnabled, name + " disabled");
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
    static void Count(int n)
    {
        view.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate {}));
        string label = ((Button)view.FindName("BatchAction")).Content.ToString();
        Assert(label.Trim().EndsWith(n.ToString()), label);
    }
    [STAThread]
    public static int Main()
    {
        try
        {
            new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            Directory.CreateDirectory(dir);
            var x = new Item("https://youtu.be/jNQXAC9IVRw", dir, false, 0);
            var y = new Item("https://www.youtube.com/watch?v=jNQXAC9IVRw", dir, false, 0);
            Assert(Batch.Target(x) == Batch.Target(y), "youtube");
            Assert(Batch.Target(x) != Batch.Target(new Item(x.Url,dir,true,320)), "format");
            Assert(Batch.Target(x) != Batch.Target(new Item(x.Url,dir,false,720)), "quality");
            Assert(Batch.Target(x) != Batch.Target(new Item(x.Url,Path.Combine(dir,"other"),false,0)), "destination");
            y.Prefix = "02 - "; Assert(Batch.Target(x) != Batch.Target(y),"index");
            var registry = new Reservations(); int winners = 0;
            Parallel.For(0,1000,i=>{ if(registry.Acquire(x)) Interlocked.Increment(ref winners); });
            Assert(winners == 1,"reservation"); registry.Release(x); Assert(registry.Acquire(x),"release");
            var group = new QueueCard("https://example.org/list",true);
            var solo = new QueueCard("https://example.org/direct",false);
            var mix = Enumerable.Range(0,700).Select(i => {
                var item = new Item("https://example.org/video/" + (i < 660 ? i : i-660), dir, false, 0);
                item.Card = i < 480 ? group : solo;
                item.TrackIndex = i < 480 ? i+1 : 0;
                item.Prefix = i < 480 ? (i+1)+" - " : "";
                item.AsPreview(null);
                return item;
            }).ToArray();
            var file = Path.Combine(dir, "clip.mp4");
            CheckTrack();
            File.WriteAllText(file,"fixture");
            Assert(Batch.Probe(dir,file)=="Done","present");
            foreach (var item in mix.Skip(600).Take(60)) item.AsPreview(file);
            MainWindow.MarkShared(mix);
            Assert(mix.Count(i=>i.Shared)==40 && mix.Count(i=>Batch.Match(i,"saved"))==60 &&
                MainWindow.CountJobs(mix)==600, "700 appearances");
            mix[660].Selected=true;
            MainWindow.MarkShared(mix);
            Assert(MainWindow.CountJobs(mix)==601,"additional copy");
            Assert(Batch.Probe(Path.Combine(dir,"absent"),file)=="Blocked","wrong folder");
            for(int lang=0; lang<6;lang++)
                foreach(var label in new[]{"Detener","Nuevo lote","Sin acceso","Compartidas","Seleccionar visibles"})
                    Assert(!String.IsNullOrEmpty(L.At(lang,label)),"translation");
            Console.WriteLine("OK 700 = 600 + 60 + 40; explicit additional copy; invalid target");
            File.Move(file,file+".moved"); Assert(Batch.Probe(dir,file)=="Missing","move");
            File.Move(file+".moved",file);
            // Only a fresh, disposable fixture gets this read restriction.
            var denied = Path.Combine(dir,"restricted.mp4");
            File.WriteAllText(denied,"private fixture");
            var restricted = File.GetAccessControl(denied);
            var rule = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User,
                FileSystemRights.ReadData, AccessControlType.Deny);
            restricted.AddAccessRule(rule);
            try
            {
                File.SetAccessControl(denied,restricted);
                Assert(Batch.Probe(dir,denied)=="Blocked","denied ACL");
            }
            finally
            {
                var current = File.GetAccessControl(denied);
                current.RemoveAccessRuleSpecific(rule);
                File.SetAccessControl(denied,current);
            }
            Assert(Batch.Probe(dir,denied)=="Done","ACL restored");
            string disposable = Path.Combine(dir,"disposable.mp4");
            File.WriteAllText(disposable,"fixture");
            File.Delete(disposable);
            Assert(Batch.Probe(dir,disposable)=="Missing","deleted fixture");
            Console.WriteLine("OK NTFS denied/restored, deleted, moved");
            string busy = Path.Combine(dir,"busy.mp4");
            using (var held = new FileStream(busy,FileMode.Create,FileAccess.ReadWrite,FileShare.None))
            {
                held.WriteByte(1); held.Flush();
                Assert(Batch.Probe(dir,busy)=="Blocked","locked");
                var state = new QueueState();
                string[] names={"Nayarit","Colima","Sonora","Durango","Chiapas","Coahuila","Puebla","Oaxaca","Jalisco","Islas del Pacífico","Michoacán","Veracruz","Individuales"};
                for(int i=0;i<600;i++)
                {
                    int k=Math.Min(12,i/40);
                    string url="http://127.0.0.1:43829/Prueba.mp4?id="+i;
                    if(i%40==0 && k<12 || k==12) state.Cards.Add(new SavedCard { Source=url, Title=names[k], Playlist=k<12, Batch=7 });
                    var entry = new SavedItem { Url=url, Folder=dir, TrackIndex=k==12?0:i%40+1, TrackTotal=k==12?0:40,
                        Title=i==0?"Sendero del estero al mirador de la costa del Pacífico con un título largo para probar la selección y los detalles":"Toma "+(i+1).ToString("000"), State=i<480?"Done":i<490?"Failed":"Queued",
                        FilePath=i>=480?null:i>=360&&i<363?busy:i==442||i==443?file+".missing":file,
                        Error=i>=480&&i<490?"Tiempo de espera agotado":null, Failure=(int)FailureKind.Transient };
                    state.Cards.Last().Items.Add(entry);
                }
                using(var store=new QueueStore(dir)) store.Save(state);
                var m = new MainWindow(dir,dir);
                view=m.View;
                view.WindowStartupLocation=WindowStartupLocation.Manual;
                view.Left=view.Top=-20000;
                view.ShowActivated=view.ShowInTaskbar=false;
                view.Show();
                var items=m.Snapshot();
                Assert(items.Count(i=>i.State=="Done")==475,"present 475");
                Assert(items.Count(i=>i.State=="Blocked")==3,"blocked 3");
                Assert(items.Count(i=>i.State=="Missing")==2,"missing 2");
                Assert(items.Count(Batch.Attention)==15,"attention");
                Count(120);
                foreach(var id in new[]{"Links","Video","Audio","Paste","Choose","Quality","Parallel","Download","BatchAction","ClearDone","BatchFolder","CheckFiles","Rows","Batches"})
                    Assert(((FrameworkElement)view.FindName(id)).IsVisible,id);
                Assert(view.FindName("SwitchLayout")==null && view.FindName("Classic")==null,"single table");
                foreach(string mode in new[]{"light","dark"})
                {
                    Theme.Apply(view.Resources,mode);
                    foreach(double scale in new[]{1.0,1.25,1.5}) Render("Tabla-"+mode+"-"+(int)(scale*100),scale);
                    CheckSheets(m,items[0],mode);
                }
                Theme.Apply(view.Resources,"light");
                Count(120);
                foreach(string key in new[]{"Todas","Atención","Ausentes","Errores","Atención"})
                {
                    var b=((WrapPanel)view.FindName("Filters")).Children.OfType<Button>().First(v=>v.Content.ToString().StartsWith(key+" "));
                    b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Count(120);
                }
                Assert(((ListBox)view.FindName("Rows")).Items.Count==15,"filter");
                Render("Cola-clara"); Theme.Apply(view.Resources,"dark");Render("Cola-oscura");
                view.Width=694; view.Height=594; Render("Minima"); Render("Oscura-125",1.25);
                var rows=(ListBox)view.FindName("Rows");
                rows.ScrollIntoView(rows.Items[14]);
                view.UpdateLayout();
                Assert(rows.ItemContainerGenerator.ContainerFromIndex(14)!=null,"scroll to last");
                Count(120);
                Theme.Apply(view.Resources,"light");
                Render("Minima-clara"); Render("Clara-150",1.5);
                Assert(items.Where(i=>i.State=="Failed").All(i=>i.StatusText.Length<20 && !String.IsNullOrEmpty(i.AccessibleState)), "short accessible error");
                items[442].Selected=true;Count(121);items[443].Selected=true;Count(122);
                m.SaveQueue();
                var persisted = new System.Web.Script.Serialization.JavaScriptSerializer { MaxJsonLength=32*1024*1024 }
                    .Deserialize<QueueState>(File.ReadAllText(Path.Combine(dir,"queue.json")));
                Assert(persisted.Cards.SelectMany(c=>c.Items).Count(i=>i.State=="Missing" && i.Pick==true)==2, "save picks");
                Assert(persisted.Cards.SelectMany(c=>c.Items).All(t=>t.TrackTotal==(t.TrackIndex>0?40:0)), "track total");
                Assert(persisted.Cards.All(c=>c.Batch==7), "save batch");
                var issue=items[484];
                foreach(string raw in new[]{"HTTP Error 429", "HTTP Error 501", "connection reset", "timed out"})
                    Assert(DownloadFailure.Classify(raw)==FailureKind.Transient,raw);
                foreach(string raw in new[]{"copyright claim HTTP Error 403","Private video","DRM protected","Video unavailable","HTTP Error 401"})
                {
                    issue.End(null,raw,DownloadFailure.Classify(raw),raw);
                    m.ShowProblem(issue);
                    Assert(issue.Failure==FailureKind.Unavailable && !Batch.Wanted(issue) &&
                        ((Button)view.FindName("RetryProblem")).Visibility==Visibility.Collapsed,raw);
                }
                foreach(string raw in new[]{"Permission denied","No space left on device"})
                {
                    issue.End(null,raw,DownloadFailure.Classify(raw),raw);
                    m.ShowProblem(issue);
                    Assert(issue.Failure==FailureKind.Local && !Batch.CanPick(issue) &&
                        ((Button)view.FindName("ProblemFolder")).Visibility==Visibility.Visible,raw);
                }
                Render("Disco");
                string deniedHttp="HTTP Error 403: Forbidden (caused by <HTTPError 403: Forbidden>)";
                issue.End(null,deniedHttp,DownloadFailure.Classify(deniedHttp),deniedHttp);
                m.ShowProblem(issue);
                Assert(((TextBox)view.FindName("Technical")).Text=="HTTP Error 403: Forbidden","duplicate diagnostic");
                Render("Acceso-claro");Theme.Apply(view.Resources,"dark");Render("Acceso-oscuro");
                Console.WriteLine("OK local, restricted, copyright, DRM, 403, 429, 5xx and timeout");
                // Close the fixture without dispatching any network requests.
                Click("CancelAll"); view.Close();
            }
            Assert(Batch.Probe(dir,busy)=="Done","access restored");
            Console.WriteLine("OK 600 / 475 / 110 / 10 / 2 / 3; 120-121-122; identity, lock, move, filters, render");
            return 0;
        }
        catch(Exception e){ Console.Error.WriteLine(e);return 1; }
    }
}
