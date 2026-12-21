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
        }, null, 240000, System.Threading.Timeout.Infinite))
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
        return item.State == "Done" || item.State == "Failed" || item.State == "Canceled";
    }

    static async Task Submit(bool audio, params string[] links)
    {
        Find<RadioButton>(audio ? "Audio" : "Video").IsChecked = true;
        Find<ComboBox>("Parallel").SelectedIndex = 1;
        Find<TextBox>("Links").Text = String.Join(Environment.NewLine, links);
        await Dispatcher.Yield(DispatcherPriority.Background);
        Check(Find<ComboBox>("Parallel").SelectedIndex == 1, "No se pudo elegir paralelo 2.");
        Click("Download");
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
            "-v error -show_entries stream=codec_type,codec_name:format=format_name -of default=nw=1 \"" + path + "\"")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true
        };
        using (Process p = Process.Start(start))
        {
            if (!p.WaitForExit(8000)) { p.Kill(); throw new TimeoutException("ffprobe"); }
            var info = p.StandardOutput.ReadToEnd();
            Check(p.ExitCode == 0 && info.Contains("codec_type=audio"), "Sin pista de audio: " + info);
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
        Check(failed.State == "Failed", "El 404 no se marco como fallo: " + failed.State);
        Check(!String.IsNullOrWhiteSpace(failed.Info), "Fallo sin detalle para el 404.");
        Console.WriteLine("  OK fallo controlado: " + failed.Info);
        await Dispatcher.Yield(DispatcherPriority.Background);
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
        await Wait("todas en paralelo",()=>Items().Length==6 && Items().All(i=>i.State=="Active"),5);
        await Wait("progreso simultaneo",()=>Items().All(i=>i.Progress>2),22);
        Console.WriteLine("Progresos "+string.Join(", ",Items().Select(i=>i.Percent)));
        var target = Items()[0];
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
        Find<RadioButton>("Audio").IsChecked=true;
        links.Text=BaseUrl+"Prueba.mp4?id=13";
        Click("Download");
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
    static async Task PlaylistTest()
    {
        Console.WriteLine("5. Mosaico: una lista larga y otra de 3 pistas, sin barreras de 20.");
        Click("ClearDone");
        Find<RadioButton>("Video").IsChecked = true;
        Find<ComboBox>("Parallel").SelectedIndex = 2;
        Find<TextBox>("Links").Text = BaseUrl + "playlist/album.html";
        Click("Download");
        await Wait("expandir las 23 pistas", () => Items().Length == 23, 25);
        var tracks = Items().OrderBy(i => i.TrackIndex).ToArray();
        Check(tracks[4].Title.Contains("Pista"), "No se conservó el título de la pista en espera.");
        var card = app.CardsSnapshot().Single();
        Check(card.IsPlaylist && card.Header.Contains("Album de prueba") && card.Tracks.Count == 23, "Tarjeta larga incorrecta.");
        card.Expanded = true;
        queue.UpdateLayout();
        Check(Descendant<ListBox>(queue.ItemContainerGenerator.ContainerFromItem(card), "TrackList") != null,
            "Al expandir no aparece la lista de pistas.");
        Find<TextBox>("Links").Text = BaseUrl + "playlist/album.html?n=3";
        Check(((TextBlock)view.FindName("ActionText")).Text.StartsWith("Añadir"), "Falta añadir durante descargas.");
        Click("Download");
        await Wait("mostrar dos listas distintas", () => app.CardsSnapshot().Length == 2 && Items().Length == 26, 25);
        Check(app.CardsSnapshot()[1].Tracks.Count == 3, "Conteo de la segunda tarjeta incorrecto.");
        Check(tracks.Select(i => i.TrackIndex).SequenceEqual(Enumerable.Range(1, 23)), "Numeración incorrecta.");
        Check(tracks.Select(i => i.Folder).Distinct().Count() == 1 && tracks[0].Folder != folder,
            "No se creó una carpeta de álbum.");
        Stopwatch elapsed = Stopwatch.StartNew();
        bool noBarrier = false;
        while (!Items().All(Finished))
        {
            Check(Items().Count(i => i.State == "Active" && !i.InspectPlaylist) <= 3, "Se excedió el máximo de tres.");
            if (tracks[0].State == "Active" && tracks.Skip(20).Any(i => i.State == "Active" || i.State == "Done"))
                noBarrier = true;
            if (elapsed.Elapsed.TotalSeconds >= 110) throw new TimeoutException("No terminaron las listas.");
            await Task.Delay(20);
        }
        Check(noBarrier && Items().All(i => i.State == "Done"), "Persistió una barrera de 20 o falló una pista.");
        foreach (var track in tracks)
            Check(Path.GetFileName(track.FilePath).StartsWith(track.Prefix, StringComparison.Ordinal),
                "Faltó numeración de archivo.");
        Check(card.Summary == "23/23 listos" && app.CardsSnapshot()[1].Summary == "3/3 listos", "Resumen por tarjeta incorrecto.");
        Check(Directory.GetFiles(tracks[0].Folder, "*.mp4").Length == 23, "Archivos de salida incorrectos.");
        Console.WriteLine("OK 23 y 3 pistas: una tarjeta por enlace, expansión, añadir en curso, sin barrera y límite global.");
    }

    static async void Run()
    {
        try
        {
            app = new Brisa.MainWindow(folder);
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
            await RunTests(); await ParallelTest(); await PlaylistTest();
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
