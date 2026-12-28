using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

public static class Test
{
    const string BaseUrl = "http://127.0.0.1:43829/";
    static string folder;
    static Window view;
    static ListBox queue;
    static Brisa.MainWindow app;
    static int exitCode = 1;
    static string lastStatus;

    [STAThread]
    public static int Main()
    {
        using (var watchdog = new System.Threading.Timer(delegate(object state) {
            Console.Error.WriteLine("TIMEOUT: el controlador WPF no responde.");
            Environment.Exit(124);
        }, null, 320000, System.Threading.Timeout.Infinite))
        {
            try
            {
                folder = Directory.CreateDirectory(Path.Combine(
                    AppDomain.CurrentDomain.BaseDirectory, "Prueba Brisa " + Guid.NewGuid().ToString("N")
                )).FullName;
                Console.WriteLine("Destino temporal: " + folder);
                var host = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                host.Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(Run));
                host.Run();
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex);
                return 1;
            }
            return exitCode;
        }
    }

    static T Find<T>(string name) where T : FrameworkElement
    {
        T control = view.FindName(name) as T;
        if (control == null) throw new Exception("Falta " + name + " de tipo " + typeof(T).Name);
        return control;
    }

    static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    static void Click(string name)
    {
        Button button = Find<Button>(name);
        Check(button.IsEnabled, "Boton deshabilitado: " + name);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
    }

    static Brisa.Item[] Items()
    {
        return app.Snapshot();
    }

    static Brisa.Item[] Batch(params string[] urls)
    {
        return Items().Where(item => urls.Contains(item.Url)).ToArray();
    }

    static void Report()
    {
        if (queue == null) return;
        var items = Items();
        string status = String.Join(" | ", items.Select(i => i.Url.Replace(BaseUrl, "") + " " + i.State));
        if (status != lastStatus) Console.WriteLine("  " + status);
        lastStatus = status;
    }

    static async Task Wait(string goal, Func<bool> ready, int seconds)
    {
        Stopwatch watch = Stopwatch.StartNew();
        while (true)
        {
            Report();
            if (ready()) return;
            if (watch.Elapsed.TotalSeconds >= seconds)
                throw new TimeoutException("Se agoto el tiempo para " + goal);
            await Task.Delay(35);
        }
    }

    static bool Finished(Brisa.Item item)
    {
        return item.Finished;
    }

    static async Task Submit(bool audio, params string[] links)
    {
        Find<RadioButton>(audio ? "Audio" : "Video").IsChecked = true;
        Find<ComboBox>("Parallel").SelectedIndex = 1;
        Find<TextBox>("Links").Text = String.Join(Environment.NewLine, links);
        await Dispatcher.Yield(DispatcherPriority.Background);
        Check(Find<ComboBox>("Parallel").SelectedIndex == 1, "No se pudo elegir paralelo 2.");
        Click("Download");
        Click("StartPreviewSelection");
    }

    static void VerifyMedia(Brisa.Item item, bool audio)
    {
        string path = item.FilePath;
        Check(item.State == "Done", item.Url + " fallo: " + item.Info);
        Check(File.Exists(path), "No existe " + path);
        Check(Path.GetFullPath(path).StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase),
            "Archivo fuera del destino temporal: " + path);
        Check(String.Equals(Path.GetExtension(path), audio ? ".mp3" : ".mp4", StringComparison.OrdinalIgnoreCase),
            "Extension inesperada: " + path);
        Check(new FileInfo(path).Length > 1000, "Archivo vacio: " + path);
        string probe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                    "Brisa", "tools", "ffprobe.exe");
        var start = new ProcessStartInfo(probe,
            "-v error -show_entries stream=codec_type,codec_name:format=format_name:format_tags=track,artist,album -of default=nw=1 \"" + path + "\"")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true
        };
        using (Process p = Process.Start(start))
        {
            if (!p.WaitForExit(8000)) { p.Kill(); throw new TimeoutException("ffprobe"); }
            var info = p.StandardOutput.ReadToEnd();
            Check(p.ExitCode == 0 && info.Contains("codec_type=audio"), "Sin pista de audio: " + info);
            if (audio)
            {
                string tag = info.Split('\r','\n').FirstOrDefault(s=>s.StartsWith("TAG:track="));
                string expected = item.TrackIndex == 0 ? null : "TAG:track=" + item.TrackIndex +
                    (item.TrackTotal>0 ? "/" + item.TrackTotal : "");
                Check(tag==expected && !info.Contains("TAG:artist=") && !info.Contains("TAG:album="),info);
                Console.WriteLine("ID3 " + Path.GetFileName(path) + " " + (tag ?? "no track"));
            }
            Check(audio
                ? info.Contains("codec_name=mp3") && info.Contains("format_name=mp3") && !info.Contains("codec_type=video")
                : info.Contains("codec_type=video") && info.Contains("mp4"),
                "Contenido inesperado para " + path + ": " + info);
        }
        Console.WriteLine("  OK ffprobe: " + Path.GetFileName(path));
    }

    static async Task RunTests()
    {
        Console.WriteLine("1. Dos enlaces validos, uno inexistente (404) y lineas invalidas.");
        string clip = BaseUrl + "Prueba.mp4?a=1", missing = BaseUrl + "NoExiste.mp4?a=2";
        await Submit(false, clip, "no es una URL", "", "https://", missing);
        await Wait("crear el lote mixto", () => Batch(clip, missing).Length == 2, 6);
        Check(Items().Length == 2, "Se admitieron lineas invalidas.");
        await Wait("terminar MP4 y 404", () => Batch(clip, missing).All(Finished), 35);
        var video = Batch(clip).Single();
        VerifyMedia(video, false);
        var failed = Batch(missing).Single();
        Check(failed.Failure == Brisa.FailureKind.Unavailable && failed.RawError.Contains("404"), "El 404 no conservó la clasificación y el diagnóstico.");
        Check(failed.State == "Failed", "El 404 no se marco como fallo: " + failed.State);
        Check(!String.IsNullOrWhiteSpace(failed.Info), "Fallo sin detalle para el 404.");
        Console.WriteLine("  OK fallo controlado: " + failed.Info);
        await Dispatcher.Yield(DispatcherPriority.Background);
        var discardVideo = CardButton(video.Card, "RemoveCard");
        Check(discardVideo != null, "Falta papelera para un archivo completado.");
        discardVideo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, discardVideo));
        Click("ClearDone");
        await Wait("limpiar MP4", () => Batch(clip).Length == 0, 4);
        Check(File.Exists(video.FilePath), "Limpiar la cola borro el MP4.");

        Console.WriteLine("2. Extraer MP3 sin perder el MP4 anterior.");
        string audio = BaseUrl + "Prueba.mp4?a=3";
        await Submit(true, audio);
        await Wait("terminar MP3", () => Batch(audio).Any(Finished), 35);
        VerifyMedia(Batch(audio).Single(), true);
        Check(File.Exists(video.FilePath), "Extraer audio borro el MP4 anterior.");
        await Dispatcher.Yield(DispatcherPriority.Background);
        Click("ClearDone");
        await Wait("limpiar MP3", () => Batch(audio).Length == 0, 4);

        Console.WriteLine("3. Tres enlaces, dos activos, uno en cola y cancelacion global.");
        string[] urls = { BaseUrl + "Lenta.mp4?a=4", BaseUrl + "Prueba.mp4?a=5", BaseUrl + "Falta.mp4?a=6" };
        await Submit(false, urls);
        await Wait("alcanzar el limite de dos activos", () => {
            var items = Batch(urls);
            int active = items.Count(i => i.State == "Active");
            Check(active <= 2, "Se supero el limite de dos descargas.");
            return active == 2 && items.Count(i => i.State == "Queued") == 1;
        }, 8);
        Click("CancelAll");
        await Wait("cancelar las tres tareas", () => {
            var items = Batch(urls);
            return items.Length == 3 && items.All(Finished);
        }, 12);
        Check(Batch(urls).All(i => i.State == "Canceled"), "Quedo alguna tarea sin cancelar.");
        await Task.Delay(550);
        Check(Batch(urls).All(i => i.State == "Canceled"), "Cambio de estado tras cancelar.");
        Console.WriteLine("  OK CancelAll y limite de dos descargas.");

        Console.WriteLine("4. Cancelar una transferencia lenta ya iniciada.");
        string slow = BaseUrl + "Lenta.mp4?a=7";
        await Submit(false, slow);
        await Wait("activar transferencia lenta", () => Batch(slow).Any(i => i.State == "Active"), 6);
        await Task.Delay(3500);
        Check(Batch(slow).Single().State == "Active", "La descarga lenta termino antes de cancelar.");
        Click("CancelAll");
        await Wait("cancelar descarga lenta", () => Batch(slow).Any(i => i.State == "Canceled"), 12);
        await Task.Delay(600);
        Check(!Items().Any(i => !Finished(i)), "Tareas sin terminar despues de cancelar.");
        Check(File.Exists(video.FilePath), "El MP4 de la primera prueba desaparecio.");
        Console.WriteLine("OK: pruebas de enlaces individuales.");
    }

    static Button RowAction(DependencyObject obj) {
        if (obj is Button && ((Button)obj).Name == "Action") return (Button)obj;
        for (int i=0; i<System.Windows.Media.VisualTreeHelper.GetChildrenCount(obj); i++) {
            var match = RowAction(System.Windows.Media.VisualTreeHelper.GetChild(obj,i));
            if(match != null) return match;
        }
        return null;
    }

    static async Task ParallelTest() {
        Click("ClearDone");
        var links = Find<TextBox>("Links");
        var parallel = Find<ComboBox>("Parallel");
        parallel.SelectedIndex = 9;
        var urls = Enumerable.Range(1,6).Select(i=>BaseUrl + "Lenta.mp4?v=" + i).ToArray();
        links.Text = string.Join(Environment.NewLine,urls) + " " + urls[0];
        Click("Download");
        Click("StartPreviewSelection");
        await Wait("todas en paralelo",()=>Items().Length==6 && Items().All(i=>i.State=="Active"),5);
        await Wait("progreso simultaneo",()=>Items().All(i=>i.Progress>2),22);
        Console.WriteLine("Progresos "+string.Join(", ",Items().Select(i=>i.Percent)));
        var target = Items()[0];
        Check(!target.Card.Expanded, "La tarjeta debe iniciar cerrada.");
        OpenCard(target.Card);
        queue.ScrollIntoView(target.Card);
        queue.UpdateLayout();
        var button = RowAction(queue.ItemContainerGenerator.ContainerFromItem(target.Card));
        Check(button!=null,"Falta cancelar");
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
        await Wait("cancelar una",()=>target.State=="Canceled",8);
        Check(Items().Count(i=>i.State=="Active")==5,"Cancelar afecto a las demas");
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
        await Wait("reintento",()=>target.State=="Active" && target.Progress>0,16);
        Click("CancelAll");
        await Wait("cancelar todas",()=>Items().All(i=>i.State=="Canceled"),10);
        Click("ClearDone");
        parallel.SelectedIndex = 0;
        links.Text = BaseUrl + "Prueba.mp4?id=12";
        Click("Download");
        Click("StartPreviewSelection");
        Find<RadioButton>("Audio").IsChecked=true;
        links.Text=BaseUrl+"Prueba.mp4?id=13";
        Click("Download");
        Click("StartPreviewSelection");
        Check(Items()[1].State=="Queued","No se respeto la cola de 1");
        await Wait("iniciar automaticamente la siguiente tarea",()=>Items().All(Finished),28);
        VerifyMedia(Items()[0],false);
        VerifyMedia(Items()[1],true);
        Console.WriteLine("OK paralelismo, deduplicacion, cancelar uno y reintentar, cola continua");
    }
    static T Descendant<T>(DependencyObject obj, string name) where T : FrameworkElement
    {
        if (obj == null) return null;
        var match = obj as T;
        if (match != null && match.Name == name) return match;
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(obj); i++)
        {
            var child = Descendant<T>(System.Windows.Media.VisualTreeHelper.GetChild(obj, i), name);
            if (child != null) return child;
        }
        return null;
    }
    static void OpenCard(Brisa.QueueCard card)
    {
        if (card.Expanded) return;
        queue.ScrollIntoView(card);
        queue.UpdateLayout();
        var exp = Descendant<Expander>(queue.ItemContainerGenerator.ContainerFromItem(card), "CardExpander");
        Check(exp != null, "No se encontró la tarjeta.");
        var toggle = exp.Template.FindName("HeaderSite", exp) as System.Windows.Controls.Primitives.ToggleButton;
        Check(toggle != null && !exp.IsExpanded, "Falta el encabezado desplegable.");
        toggle.GetType().GetMethod("OnClick", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            .Invoke(toggle, new object[0]);
        queue.UpdateLayout();
        Check(card.Expanded && exp.IsExpanded, "El encabezado no abrió los detalles.");
    }

    static Button CardButton(Brisa.QueueCard card, string name)
    {
        queue.ScrollIntoView(card);
        queue.UpdateLayout();
        return Descendant<Button>(queue.ItemContainerGenerator.ContainerFromItem(card), name);
    }
    static void ClickCard(Brisa.QueueCard card, string name)
    {
        OpenCard(card);
        var button = CardButton(card, name);
        Check(button != null && button.IsEnabled, "Botón de tarjeta no disponible: " + name);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
    }

    static async Task AllDirect180()
    {
        var links = Enumerable.Range(1, 180).Select(i => BaseUrl + "Prueba.mp4?stress_direct=" + i).ToArray();
        string storage = Path.Combine(folder, "cola-180");
        string previewRoot = Directory.CreateDirectory(Path.Combine(folder, "solo-previas")).FullName;
        var direct = new Brisa.MainWindow(previewRoot, storage);
        var win = direct.View;
        win.WindowStartupLocation = WindowStartupLocation.Manual;
        win.Left = win.Top = -30000; win.Opacity = 0; win.ShowActivated = win.ShowInTaskbar = false;
        win.Show();
        try
        {
            ((TextBox)win.FindName("Links")).Text = String.Join(Environment.NewLine, links);
            var button = (Button)win.FindName("Download");
            Check(button.IsEnabled, "El botón no aceptó 180 enlaces.");
            var clock = Stopwatch.StartNew();
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Console.WriteLine("180 PREVIAS RENDERIZADAS ms=" + clock.ElapsedMilliseconds);
            var snapshot = direct.Snapshot();
            Check(snapshot.Length == 180 && snapshot.Select(i => i.Url).SequenceEqual(links) &&
                snapshot.All(i => i.State == "Preview" && i.FilePath == null), "No preparó los 180 enlaces en orden.");
            await Task.Delay(1000);
            Check(snapshot.All(i => i.State == "Preview") && !Directory.GetFiles(previewRoot, "*.mp4").Any(),
                "Empezó a descargar sin confirmación.");
            direct.SaveQueue();
        }
        finally { win.Close(); }
        using (var store = new Brisa.QueueStore(storage))
        {
            var saved = store.Load();
            Check(saved.Cards.Count == 180 && saved.Cards.Select(c => c.Source).SequenceEqual(links) &&
                saved.Cards.All(c => c.Items.Count == 1 && c.Items[0].State == "Preview"), "No guardó las 180 vistas previas en orden.");
        }
        Console.WriteLine("OK 180 enlaces directos: orden, cero descargas, persistencia.");
    }

    static async Task MixedPreviewAndTrashTest()
    {
        Console.WriteLine("7. Vista previa masiva y papelera sin borrar archivos.");
        Click("ClearDone");
        string listUrl = BaseUrl + "playlist/album.html?n=3";
        string slow = BaseUrl + "Lenta.mp4?quitar=1";
        int n = Environment.GetEnvironmentVariable("BRISA_STRESS_180") == "1" ? 178 : 27;
        string[] direct = Enumerable.Range(1, n).Select(i => BaseUrl + "Prueba.mp4?mezcla=" + i).Concat(new[] { slow }).ToArray();
        Find<TextBox>("Links").Text = String.Join(Environment.NewLine, new[] { listUrl }.Concat(direct));
        Click("Download");
        await Wait("mezcla de playlist y 28 enlaces", () => Items().Length == direct.Length + 3 && Items().All(i => i.State == "Preview"), 25);
        await Task.Delay(350);
        Check(Items().All(i => i.State == "Preview") && Batch(direct).All(i => i.FilePath == null), "Un enlace mixto descargó sin confirmación.");
        var list = app.CardsSnapshot().First(c => c.IsPlaylist);
        Check(!list.Expanded, "La lista se abrió al agregarla.");
        OpenCard(list);
        var firstTrack = list.Tracks[0];
        queue.UpdateLayout();
        var panel = Descendant<ListBox>(queue.ItemContainerGenerator.ContainerFromItem(list), "TrackList");
        Check(panel != null, "La papelera de pista no tiene lista.");
        panel.ScrollIntoView(firstTrack); panel.UpdateLayout();
        var removeTrack = Descendant<Button>(panel.ItemContainerGenerator.ContainerFromItem(firstTrack), "RemoveTrack");
        Check(removeTrack != null && removeTrack.IsVisible, "Falta papelera de pista.");
        removeTrack.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, removeTrack));
        Check(list.Tracks.Count == 2 && !Items().Contains(firstTrack) && list.Tracks[0].TrackIndex == 2 &&
            list.Tracks[0].Prefix == "02 - ", "Quitar una pista renumeró o no retiró lo esperado.");
        var closedCard = app.CardsSnapshot().First(c => !c.IsPlaylist && c.Source != slow);
        var remove = CardButton(closedCard, "RemoveCard");
        Check(remove != null && remove.IsVisible && !closedCard.Expanded, "La papelera de tarjeta requiere abrirla.");
        remove.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, remove));
        Check(!app.CardsSnapshot().Contains(closedCard) && !closedCard.Expanded, "No se quitó la tarjeta cerrada.");
        var slowItem = Batch(slow).Single();
        foreach (var i in Items()) i.Selected = i == slowItem;
        Click("StartPreviewSelection");
        await Wait("iniciar la única pista seleccionada", () => slowItem.State == "Active", 8);
        Check(Items().Where(i => i != slowItem).All(i => i.State == "Preview"), "Se descargaron pistas no seleccionadas.");
        var removeSlow = CardButton(slowItem.Card, "RemoveCard");
        Check(removeSlow != null && removeSlow.IsVisible, "No se puede quitar una descarga activa desde la tarjeta.");
        removeSlow.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, removeSlow));
        await Wait("apagar trabajo retirado", () => slowItem.State == "Canceled" && !Items().Contains(slowItem), 14);
        Console.WriteLine("OK mezcla, orden original al quitar, papelera cerrada y cancelación activa.");
    }

    static async Task PlaylistTest()
    {
        Console.WriteLine("5. Vista previa de 23 y 3 pistas; selección, cola continua y deduplicación.");
        Click("ClearDone");
        Find<RadioButton>("Video").IsChecked = true;
        Find<ComboBox>("Parallel").SelectedIndex = 2;
        Find<TextBox>("Links").Text = BaseUrl + "playlist/album.html";
        Click("Download");
        await Wait("vista previa de 23 pistas", () => Items().Length == 23, 25);
        var tracks = Items().OrderBy(i => i.TrackIndex).ToArray();
        var card = app.CardsSnapshot().Single();
        Check(!card.Expanded, "La lista se desplegó sola.");
        Check(tracks.All(i => i.State == "Preview") && card.HasSelection, "Se descargó sin confirmar la vista previa.");
        Check(tracks[4].Title.Contains("Pista"), "Faltan títulos de pista.");
        Check(!Directory.Exists(tracks[0].Folder), "La vista previa creó una carpeta de descarga.");
        ClickCard(card, "StartCard");
        await Wait("primera pista en curso",()=>tracks[0].State=="Active",6);
        Find<TextBox>("Links").Text = BaseUrl + "playlist/album.html?n=3";
        Check(((TextBlock)view.FindName("ActionText")).Text == "Vista previa", "La vista previa desapareció durante una descarga.");
        Click("Download");
        await Wait("mostrar segunda vista previa", () => app.CardsSnapshot().Length == 2 && Items().Length == 26, 25);
        var shortCard = app.CardsSnapshot()[1];
        Check(shortCard.Tracks.All(i => i.State == "Preview" && i.Selected), "Vista previa de 3 incorrecta.");
        shortCard.Tracks[2].Selected = false;
        ClickCard(shortCard, "StartCard");
        Check(shortCard.Tracks[2].State == "Skipped", "La pista desmarcada entró a la cola.");
        Stopwatch elapsed = Stopwatch.StartNew();
        bool noBarrier = false;
        while (!Items().All(Finished))
        {
            Check(Items().Count(i => i.State == "Active" && !i.InspectPlaylist) <= 3, "Se excedió el máximo de tres.");
            if (tracks[0].State == "Active" && tracks.Skip(20).Any(i => i.State == "Active" || i.State == "Done"))
                noBarrier = true;
            if (elapsed.Elapsed.TotalSeconds >= 115) throw new TimeoutException("No terminaron las listas.");
            await Task.Delay(20);
        }
        Check(noBarrier && tracks.All(i => i.State == "Done"), "Persistió una barrera de 20 o falló una pista.");
        Check(shortCard.Tracks.Count(i => i.State == "Done") == 2, "No terminó la selección de 2 pistas.");
        Check(Directory.GetFiles(tracks[0].Folder, "*.mp4").Length == 23, "Archivos de salida incorrectos.");
        Find<TextBox>("Links").Text = BaseUrl + "playlist/album.html?n=3";
        Click("Download");
        await Wait("vista previa con duplicados", () => app.CardsSnapshot().Length == 3 && Items().Length == 29, 25);
        var dup = app.CardsSnapshot()[2];
        Check(dup.Tracks.Count(i => !i.Selected && File.Exists(i.FilePath)) == 2 &&
            dup.Tracks.Count(i => i.Selected) == 1, "No se saltaron las dos pistas ya existentes.");
        ClickCard(dup, "StartCard");
        await Wait("descargar solo la nueva", () => dup.Tracks.All(Finished), 30);
        Check(dup.Tracks.Count(i => i.State == "Skipped") == 2 && dup.Tracks.Count(i => i.State == "Done") == 1,
            "El historial no evitó dos descargas repetidas.");
        Console.WriteLine("OK vista previa, 23/3 pistas, límite global, desmarcar y omitir dos duplicados.");
    }

    static async Task RestoreTest()
    {
        Console.WriteLine("6. Recuperar una tarea activa sin arrancarla sola.");
        string storage = Path.Combine(folder, "cola-prueba");
        string url = BaseUrl + "Prueba.mp4?restaurar=1";
        string completed = Items().First(i => i.State == "Done").FilePath;
        using (var store = new Brisa.QueueStore(storage))
        {
            var state = new Brisa.QueueState();
            var entry = new Brisa.SavedCard { Source = url, Title = "Recuperada", Playlist = false };
            entry.Items.Add(new Brisa.SavedItem { Url = url, Folder = folder, Title = "Pendiente al cerrar",
                State = "Active", Quality = 0, Selected = true });
            state.Cards.Add(entry);
            var done = new Brisa.SavedCard { Source = BaseUrl + "Prueba.mp4?ya=1", Title = "Completada", Playlist = false };
            done.Items.Add(new Brisa.SavedItem { Url = done.Source, Folder = folder, Title = "Ya está",
                State = "Done", FilePath = completed, Selected = true });
            state.Cards.Add(done);
            store.Save(state);
        }
        var recovered = new Brisa.MainWindow(folder, storage);
        recovered.View.WindowStartupLocation = WindowStartupLocation.Manual;
        recovered.View.Left = -30000; recovered.View.Top = -30000; recovered.View.Opacity = 0;
        recovered.View.ShowActivated = recovered.View.ShowInTaskbar = false;
        recovered.View.Show();
        try
        {
            var restored = recovered.Snapshot();
            Check(restored.Length == 2 && restored[0].State == "Queued" && restored[1].State == "Done",
                "No se restauraron ambos estados.");
            await Task.Delay(900);
            Check(restored[0].State == "Queued", "La cola restaurada arrancó sin confirmación.");
            var button = (Button)recovered.View.FindName("ResumeQueue");
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
            await Wait("retomar la tarea pendiente", () => restored[0].State == "Done", 30);
            Check(restored[1].FilePath == completed, "La tarea completada se alteró.");
        }
        finally { recovered.View.Close(); }
        using (var store = new Brisa.QueueStore(storage))
            Check(store.Load().Cards.All(c => c.Items.All(i => i.State == "Done")), "La cola final no quedó guardada.");
        Check(Brisa.DownloadFailure.Classify("HTTP Error 503: Service Unavailable") == Brisa.FailureKind.Transient,
            "503 incorrecto");
        Check(Brisa.DownloadFailure.Classify("This video is no longer available due to a copyright claim") == Brisa.FailureKind.Unavailable,
            "copyright incorrecto");
        Check(Brisa.DownloadFailure.Classify("HTTP Error 403: Forbidden") == Brisa.FailureKind.Forbidden, "403 genérico incorrecto.");
        Console.WriteLine("OK restauración manual, estado final guardado y clasificación de errores.");
    }

    static async Task ErrorFlow()
    {
        string root=Directory.CreateDirectory(Path.Combine(folder,"errors")).FullName;
        var ui = new Brisa.MainWindow(root,Path.Combine(root,"store"));
        var win = ui.View;
        win.WindowStartupLocation=WindowStartupLocation.Manual;
        win.Left=win.Top=-30000;
        win.ShowInTaskbar=win.ShowActivated=false;
        win.Show();
        Action<string> press = name=>{
            var b=(Button)win.FindName(name);
            Check(b.IsEnabled && b.Visibility==Visibility.Visible,name);
            b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,b));
        };
        var links=(TextBox)win.FindName("Links");
        links.Text=String.Join("\n",new[]{"Once","Deny","Busy","Always","Prueba"}.Select(n=>BaseUrl+n+".mp4"));
        press("Download");press("BatchAction");
        var data=ui.Snapshot();
        await Wait("local errors",()=>data.All(t=>t.Finished),90);
        foreach(var i in data) Console.WriteLine("Fixture "+i.Url+" "+i.State+" "+i.Failure+" "+i.RawError);
        Check(data.Length==5 && data[2].State=="Done" && data[3].Failure==Brisa.FailureKind.Transient && data[4].State=="Done","503 or queue");
        foreach(var t in data.Take(2))
        {
            Check(t.Failure==Brisa.FailureKind.Forbidden && !Brisa.Batch.CanPick(t),"403 bulk");
            ui.ShowProblem(t);
            var retry=(Button)win.FindName("RetryProblem");
            Check(!retry.IsEnabled,"403 unconfirmed");
            var check=(CheckBox)win.FindName("Authorized");
            check.IsChecked=true;
            check.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,check));
            press("RetryProblem");
            await Wait("authorized",()=>t.Finished,40);
        }
        Check(data[0].State=="Done" && data[1].Failure==Brisa.FailureKind.Forbidden,"403 results");
        ui.ShowProblem(data[1]);
        Check(((Button)win.FindName("RetryProblem")).Visibility==Visibility.Collapsed,"403 limit");
        press("DismissProblem");
        press("AddBatch");
        links.Text=BaseUrl+"Stop.mp4";
        press("Download");press("BatchAction");
        var stop=ui.Snapshot().Last();
        await Wait("backoff",()=>stop.Info.Contains("2 s"),35);
        press("BatchAction");
        await Wait("held",()=>stop.State=="Held",8);
        using(var client=new System.Net.WebClient())
        {
            client.Proxy=null;
            string counts=client.DownloadString(BaseUrl+"counts");
            Console.WriteLine(counts);
            Check(counts.Contains("\"/Deny.mp4\":2") && counts.Contains("\"/Always.mp4\":3") && counts.Contains("\"/Stop.mp4\":1"),counts);
        }
        ui.SaveQueue();win.Close();
        var again=new Brisa.MainWindow(root,Path.Combine(root,"store"));
        Check(again.Snapshot()[1].AccessRetried,"403 persisted");
        again.View.Close();
        Console.WriteLine("OK 403 manual once, 503 bounded, stop and persistence");
    }

    static async Task CompactFlow()
    {
        string root = Directory.CreateDirectory(Path.Combine(folder, "compact")).FullName;
        string store = Path.Combine(root, "state");
        var ui = new Brisa.MainWindow(root, store);
        var win = ui.View;
        win.WindowStartupLocation = WindowStartupLocation.Manual;
        win.ShowInTaskbar = win.ShowActivated = false;
        win.Left = win.Top = -30000;
        win.Show();
        Action<string> press = name => {
            var button = (Button)win.FindName(name);
            Check(button.IsEnabled, name + " disabled");
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,button));
        };
        var links = (TextBox)win.FindName("Links");
        links.Text = BaseUrl + "Prueba.mp4?compact=1\n" + BaseUrl + "Prueba.mp4?compact=1";
        press("Download");
        Check(ui.Snapshot().Length==1, "duplicate input");
        press("AddBatch"); press("ReturnQueue");
        Check(ui.Snapshot().Single().Selected, "navigation changed selection");
        press("BatchAction");
        await Wait("compact MP4", ()=>ui.Snapshot().Single().Finished,30);
        VerifyMedia(ui.Snapshot().Single(),false);
        press("BatchAction");
        ((RadioButton)win.FindName("Audio")).IsChecked=true;
        links.Text = BaseUrl + "Prueba.mp4?compact=2";
        press("Download"); press("BatchAction");
        await Wait("compact MP3", ()=>ui.Snapshot().Last().Finished,30);
        VerifyMedia(ui.Snapshot().Last(),true);
        press("BatchAction");
        links.Text=BaseUrl+"Lenta.mp4?compact=3";
        press("Download"); press("BatchAction");
        await Wait("compact running",()=>ui.Snapshot().Last().State=="Active",10);
        press("BatchAction");
        await Wait("compact stop",()=>ui.Snapshot().Last().State=="Held",12);
        ui.SaveQueue(); win.Close();
        var reopened = new Brisa.MainWindow(root,store);
        var restored = reopened.Snapshot();
        Check(restored.Count(i=>i.State=="Done")==2 && restored.Last().State=="Held" &&
            restored.Last().Selected && restored.Select(i=>i.Card.Batch).Distinct().Count()==3,"compact restart");
        reopened.View.Close();
        var album = new Brisa.MainWindow(root, Path.Combine(root,"album-state"));
        win = album.View;
        win.WindowStartupLocation = WindowStartupLocation.Manual;
        win.ShowInTaskbar = win.ShowActivated = false;
        win.Left = win.Top = -30000;
        win.Show();
        ((RadioButton)win.FindName("Audio")).IsChecked=true;
        ((TextBox)win.FindName("Links")).Text=BaseUrl+"playlist/album.html";
        press("Download");
        await Wait("ID3 preview",()=>album.Snapshot().Length==23,40);
        var list=album.Snapshot();
        int[] positions={1,2,4,23};
        foreach(var t in list) t.Selected=positions.Contains(t.TrackIndex);
        await Dispatcher.Yield(DispatcherPriority.Background);
        press("BatchAction");
        var chosen=list.Where(t=>positions.Contains(t.TrackIndex)).ToArray();
        await Wait("ID3 playlist",()=>chosen.All(t=>t.Finished),90);
        Check(chosen.Select(t=>t.TrackIndex).SequenceEqual(positions),"track positions");
        foreach(var t in chosen)
        {
            Check(t.TrackTotal==23 && t.State=="Done" && Path.GetFileName(t.FilePath).StartsWith(t.TrackIndex.ToString("00")+" - "),t.Info);
            VerifyMedia(t,true);
        }
        Check(Directory.GetFiles(chosen[0].Folder,"*.mp3").Length==4,"ID3 selection");
        win.Close();
        Console.WriteLine("OK compact WPF MP4 MP3, stop, navigation and three persisted batches");
    }

    static async void Run()
    {
        try
        {
            var sample = "https://www.youtube.com/watch?v=jNQXAC9IVRw&list=EXAMPLE";
            var thumb = Brisa.PreviewImages.Address(sample);
            Check(thumb != null && thumb.AbsoluteUri == "https://i.ytimg.com/vi/jNQXAC9IVRw/mqdefault.jpg", "URL de miniatura");
            Check(Brisa.PreviewImages.Address("https://youtube.com.example.org/watch?v=jNQXAC9IVRw") == null, "Se aceptó un origen inesperado.");
            Check(Brisa.PreviewImages.Decode(new MemoryStream(new byte[]{1, 2, 3})) == null, "JPEG inválido");
            var sampleTrack = new Brisa.Item(sample, folder, true, 320) { TrackIndex = 16, Prefix = "16 - " };
            Check(sampleTrack.DisplayTitle == "Video 16", "No usar la URL como título.");
            sampleTrack.SetPreviewTitle("Traigo Ganas");
            sampleTrack.End(Path.Combine(folder, "16 - Traigo Ganas [jNQXAC9IVRw].mp3"), null);
            Check(sampleTrack.DisplayTitle == "Traigo Ganas" && sampleTrack.FilePath.EndsWith(".mp3"), "Se mostró el nombre interno.");
            var raw = "[youtube] jNQXAC9IVRw: Video unavailable. It was removed following a copyright report.";
            sampleTrack.End(null, raw, Brisa.DownloadFailure.Classify(raw), raw);
            Check(sampleTrack.Info == "Retirado por derechos de autor" && sampleTrack.Detail.Contains(raw), "Resumen y diagnóstico de copyright.");
            string orderedJson = @"{""title"":""Orden"",""playlist_count"":105,""entries"":[
                {""url"":""https://example.com/7"",""playlist_index"":7},null,
                {""url"":""https://example.com/3"",""playlist_index"":3},
                {""url"":""https://example.com/4""}]}";
            var ordered = Brisa.Playlist.Parse(orderedJson, System.Threading.CancellationToken.None);
            Check(ordered.TrackTotal==105 && ordered.Positions.SequenceEqual(new[] {3, 4, 7}) &&
                ordered.FilePrefix(0) == "003 - " && ordered.FilePrefix(2) == "007 - ", "Se perdió posición o número original.");
            Check(Brisa.Playlist.InspectionUrl(new Uri("https://youtu.be/jNQXAC9IVRw?si=a&list=PLDemo")).AbsoluteUri ==
                "https://www.youtube.com/playlist?list=PLDemo", "El enlace mixto dejó de detectar la playlist.");
            string reserved = ordered.CreateFolder(folder);
            Check(ordered.CreateFolder(folder, new[]{reserved}) != reserved, "Dos playlists reservaron la misma carpeta.");
            Console.WriteLine("VISTA PREVIA, TITULOS Y POSICIONES: OK");

            app = new Brisa.MainWindow(folder);
            app.UseCards(true);
            view = app.View;
            view.WindowStartupLocation = WindowStartupLocation.Manual;
            view.Left = view.Top = -30000;
            view.ShowActivated = view.ShowInTaskbar = false;
            view.Opacity = 0;
            view.Show();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            queue = Find<ListBox>("QueueList");
            Check(app.ParallelLimit == 10, "Equilibrado no tiene 10");
            Find<ComboBox>("Parallel").SelectedIndex = 24;
            Check(app.ParallelLimit == 25 && Find<ComboBox>("Parallel").Items.Count == 25, "Tope incorrecto");
            if (Environment.GetEnvironmentVariable("BRISA_ERRORS_ONLY") == "1") { await ErrorFlow(); exitCode=0; return; }
            if (Environment.GetEnvironmentVariable("BRISA_ONLY_MIX") != "1")
            {
                if (Environment.GetEnvironmentVariable("BRISA_QUEUE_FOCUS") != "1") { await RunTests(); await ParallelTest(); }
                await PlaylistTest(); await RestoreTest();
            }
            if (Environment.GetEnvironmentVariable("BRISA_STRESS_180") == "1") await AllDirect180();
            await MixedPreviewAndTrashTest();
            await CompactFlow();
            await ErrorFlow();
            Console.WriteLine("OK: todas las pruebas.");
            exitCode = 0;
            GC.KeepAlive(app);
        }
        catch (Exception ex)
        {
            exitCode = ex is TimeoutException ? 124 : 1;
            Console.Error.WriteLine(ex);
            if (queue != null)
            {
                foreach (var item in Items())
                    Console.Error.WriteLine("{0} {1} {2} {3}", item.Url, item.State, item.Info, item.FilePath);
            }
        }
        finally
        {
            try
            {
                if (queue != null && Items().Any(i => !Finished(i))) Click("CancelAll");
            }
            catch (Exception ex) { Console.Error.WriteLine(ex.Message); }
            Application.Current.Shutdown(exitCode);
        }
    }
}
