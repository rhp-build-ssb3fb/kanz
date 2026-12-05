using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Kanz.Core;
using Kanz.UI;

namespace Kanz;

internal static class Screens
{
    public static int Run(string[] args)
    {
        var dir = args.Length > 1 ? args[1] : "screens";
        Directory.CreateDirectory(dir);
        try
        {
            AppBuilder.Configure<App>()
                .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
                .UseSkia()
                .SetupWithoutStarting();

            var vm = Seed.Create();
            int ok = 0;

            var main = new MainWindow(vm) { Width = 1240, Height = 820 };
            ok += Shot(main, dir, "kanz-main-ar.png", 60);

            if (vm.Items.Count > 3)
            {
                vm.Selected = vm.Items[0];
                vm.ReaderOpen = true;
                ok += Shot(main, dir, "kanz-reader-ar.png", 40);
                vm.ReaderOpen = false;
            }

            // card sizes: small / medium / large, Arabic grid
            vm.Lang = "ar"; vm.Grid = true; vm.SearchText = ""; vm.RunSearch();
            foreach (var (key, name) in new[] { ("s", "small"), ("m", "medium"), ("l", "large") })
            {
                vm.CardSize = key;
                vm.Theme = "dark";
            Theming.Apply("dark");
                ok += Shot(main, dir, $"kanz-size-{name}.png", 60);
            }
            vm.CardSize = "m";

            // five themes, same screen, each in a fresh window so nothing is left half-repainted
            foreach (var t in Theming.All)
            {
                vm.Theme = t.Key;
                Theming.Apply(t.Key);
                var themed = new MainWindow(vm) { Width = 1240, Height = 820 };
                themed.Vm.Layout = "grid";
                themed.Vm.RunSearch();
                ok += Shot(themed, dir, $"kanz-theme-{t.Key}.png", 60);
                themed.Close();
            }
            vm.Theme = "dark";
            Theming.Apply("dark");

            // list + headlines, for a visual check of the new layouts
            vm.Layout = "list";
            ok += Shot(main, dir, "kanz-list-ar.png", 40);
            vm.Layout = "headlines";
            ok += Shot(main, dir, "kanz-headlines-ar.png", 40);
            vm.Layout = "grid";

            vm.Lang = "en";
            vm.Grid = false;
            vm.SearchText = "search";
            vm.RunSearch();
            ok += Shot(main, dir, "kanz-search-en.png", 40);

            vm.Lang = "ar";
            vm.Grid = true;
            vm.SearchText = "";
            vm.RunSearch();
            if (Application.Current != null)
                Application.Current.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
            ok += Shot(main, dir, "kanz-dark-ar.png", 60);
            if (Application.Current != null)
                Application.Current.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Light;

            var dupGroups = vm.Store.Duplicates(20);
            var dup = new DuplicatesDialog(vm, dupGroups) { Width = 820, Height = 640 };
            ok += Shot(dup, dir, "kanz-duplicates.png", 40);

            var exp = new ExportDialog { Width = 560 };
            ok += Shot(exp, dir, "kanz-export.png", 20);

            Console.WriteLine($"SCREENS: {ok} pictures written to {Path.GetFullPath(dir)}");
            return ok >= 4 ? 0 : 2;
        }
        catch (Exception ex)
        {
            Console.WriteLine("SCREENS FAIL: " + ex);
            return 1;
        }
    }

    private static int Shot(Window w, string dir, string name, int settleMs)
    {
        try
        {
            w.Show();
            Dispatcher.UIThread.RunJobs();
            var until = DateTime.UtcNow.AddMilliseconds(settleMs);
            while (DateTime.UtcNow < until)
            {
                Dispatcher.UIThread.RunJobs();
                System.Threading.Thread.Sleep(15);
            }
            var frame = w.CaptureRenderedFrame();
            if (frame == null) { Console.WriteLine($"SCREENS FAIL: {name} produced no frame"); return 0; }
            var path = Path.Combine(dir, name);
            frame.Save(path);
            var size = new FileInfo(path).Length;
            Console.WriteLine($"SCREEN {name}: {size} bytes");
            return size > 5000 ? 1 : 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"SCREENS FAIL: {name}: {ex.Message}");
            return 0;
        }
    }
}
