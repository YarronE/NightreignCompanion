using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace NightreignCompanion.App;

public sealed class App : Application
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args is ["--prepare-route-armory"]) return StaticArmory.Prepare();
        if (args is ["--check-client"]) return StaticArmory.ClientReport();
        if (args is not ["--ironeye-practice"]) _ = InstalledClient.Begin();
        var app = new App { ShutdownMode = ShutdownMode.OnMainWindowClose };
        app.InstallTheme();
        if (args is ["--ironeye-practice"])
            return app.Run(new CoachPracticeWindow { WindowStartupLocation = WindowStartupLocation.CenterScreen });
        if (args is ["--dodge-practice"])
            return app.Run(new FramePracticeWindow(startWithTells: true) { WindowStartupLocation = WindowStartupLocation.CenterScreen });
        if (args is ["--builds"] or ["--builds-smoke"])
            return app.Run(new BuildDeskWindow(check: args[0] == "--builds-smoke"));
        if (args is ["--route-lab"] or ["--route-lab-smoke"])
        {
            var lab = new ExpeditionLabWindow(args[0]=="--route-lab-smoke");
            return app.Run(lab);
        }
        if (args is ["--game-overlay"])
        {
            // A new outing should never inherit the workbench's saved session.
            var play=new LivePilotWindow(playMode:true) {ShowActivated=false};
            var started=false;
            play.Loaded+=async (_,_)=>{
                if(started) return;
                started=true;
                await play.StartPlayAsync();
            };
            return app.Run(play);
        }
        if (args.FirstOrDefault() == "--relic-replay")
        {
            var live = new LivePilotWindow { ShowActivated=false, ShowInTaskbar=false, Left=-16000, Top=-16000, WindowStartupLocation=WindowStartupLocation.Manual };
            live.Loaded += async (_,_) =>
            {
                var report=Path.Combine(RepositoryPaths.FindRoot(),"local","validation","relic-replay.json");Directory.CreateDirectory(Path.GetDirectoryName(report)!);
                try {await live.ReplayRelicsAsync(args.Skip(1),report);app.Shutdown(0);}
                catch(Exception ex){File.WriteAllText(report,ex.ToString());app.Shutdown(1);}
            };
            return app.Run(live);
        }
        if (args.FirstOrDefault() is "--window-replay" or "--rite-walkthrough")
        {
            var play=new LivePilotWindow(playMode:true, coachPreferences: new(null)) {ShowActivated=false,ShowInTaskbar=false,
                WindowStartupLocation=WindowStartupLocation.Manual,Left=-16000,Top=-16000};
            play.Loaded+=async (_,_)=>{
                var root=Path.Combine(RepositoryPaths.FindRoot(),"local","validation");
                var ritual = args[0] == "--rite-walkthrough";
                var coaching = !ritual && args.Length is 8 or 17 && args[1] == "--coaching";
                if (coaching) root = Path.Combine(root, args.Length == 8 ? "ironeye-opening" : "ironeye-replay");
                Directory.CreateDirectory(root);
                var report=Path.Combine(root, ritual ? "rite-walkthrough.txt" : "window-replay.txt");
                try
                {
                    if (ritual) await play.RunRiteWalkthroughAsync(args[1..], report);
                    else await play.RunWindowReplayAsync(coaching ? args[2..] : args[1..], report, coaching);
                    app.Shutdown(0);
                }
                catch(Exception ex){File.AppendAllText(report,ex.ToString());app.Shutdown(1);}
            };
            return app.Run(play);
        }
        if (args.FirstOrDefault() == "--overlay-replay")
        {
            var live = new LivePilotWindow(playMode:true) { ShowActivated = false, ShowInTaskbar = false, Left = -16000, Top = -16000, WindowStartupLocation = WindowStartupLocation.Manual };
            live.Loaded += async (_, _) =>
            {
                var report = Path.Combine(RepositoryPaths.FindRoot(), "local", "field-test", "overlay-replay.json");
                try { await live.ReplayOverlayAsync(args.Skip(1), report); app.Shutdown(0); }
                catch (Exception ex) { File.WriteAllText(report, ex.ToString()); app.Shutdown(1); }
            };
            return app.Run(live);
        }
        if (args.Contains("--overlay-smoke", StringComparer.Ordinal))
        {
            var host = new LivePilotWindow { ShowActivated = false, ShowInTaskbar = false, Left = -16000, Top = -16000, WindowStartupLocation = WindowStartupLocation.Manual }; app.MainWindow = host;
            host.Loaded += async (_, _) =>
            {
                var path = Path.Combine(RepositoryPaths.FindRoot(), "local", "validation", "overlay-smoke.txt"); Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                try { File.WriteAllText(path, await host.RunOverlaySmokeAsync()); app.Shutdown(0); }
                catch (Exception ex) { File.WriteAllText(path, ex.ToString()); app.Shutdown(1); }
            };
            return app.Run(host);
        }
        if (args.Contains("--workspace-smoke", StringComparer.Ordinal))
        {
            var workspace = new OfflineWorkspaceWindow(); app.MainWindow = workspace;
            var path = Path.Combine(RepositoryPaths.FindRoot(), "local", "validation", "workspace-smoke.txt"); Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            try { File.WriteAllText(path, workspace.RunWorkspaceSmoke()); workspace.Close(); return 0; }
            catch (Exception ex) { File.WriteAllText(path, ex.ToString()); workspace.Close(); return 1; }
        }
        if (!args.Any(arg => arg is "--live" or "--manual" or "--field-test" or "--rite-window-check" or "--smoke-test" or "--live-ui-smoke"))
        {
            var workspace = new OfflineWorkspaceWindow();
            if (args.Contains("--game-overlay", StringComparer.Ordinal))
            {
                workspace.ShowActivated = false; var started = false;
                workspace.Loaded += async (_, _) => { if (started) return; started = true; await workspace.StartInGameOverlayAsync(); };
            }
            return app.Run(workspace);
        }
        if (args.Contains("--live-ui-smoke", StringComparer.Ordinal))
        {
            var live = new LivePilotWindow();
            app.MainWindow = live;
            try
            {
                var report = live.RunUiSmoke();
                Directory.CreateDirectory(Path.Combine(RepositoryPaths.FindRoot(), "local", "validation"));
                File.WriteAllText(Path.Combine(RepositoryPaths.FindRoot(), "local", "validation", "live-ui-smoke.txt"), report);
                live.Close(); return 0;
            }
            catch (Exception ex)
            {
                File.WriteAllText(Path.Combine(RepositoryPaths.FindRoot(), "local", "validation", "live-ui-smoke.txt"), ex.ToString());
                live.Close(); return 1;
            }
        }
        if (!args.Contains("--smoke-test", StringComparer.Ordinal) && !args.Contains("--manual", StringComparer.Ordinal))
        {
            var riteCheck = args.FirstOrDefault() == "--rite-window-check";
            var field = args.Contains("--field-test", StringComparer.Ordinal) || riteCheck;
            var playMode = riteCheck || field && args.Contains("--game-overlay", StringComparer.Ordinal);
            var live = new LivePilotWindow(playMode: playMode);
            if (!field && args.Contains("--live", StringComparer.Ordinal)) live.Loaded += (_, _) => live.EnableDesktopShell();
            if (field)
            {
                live.ShowActivated = false;
                string Value(string name) { var index = Array.IndexOf(args, name); if (index < 0 || index + 1 >= args.Length) throw new ArgumentException("Missing field-test target argument: " + name); return args[index + 1]; }
                if (!long.TryParse(Value("--window-hwnd"), out var hwnd) || hwnd <= 0 || !int.TryParse(Value("--window-pid"), out var pid) || pid <= 0) throw new ArgumentException("Invalid field-test target identity.");
                var title = Value("--window-title");
                if (!riteCheck && args.Contains("--temporary-plan", StringComparer.Ordinal))
                    live.PrepareFieldPlan(Value("--trial-role"), Value("--trial-boss"), Value("--trial-party"));
                if (riteCheck)
                {
                    live.ShowInTaskbar = false;
                    live.WindowStartupLocation = WindowStartupLocation.Manual;
                    live.Left = live.Top = -16000;
                }
                live.Loaded += async (_, _) =>
                {
                    if (riteCheck)
                    {
                        var root = Path.Combine(RepositoryPaths.FindRoot(), "local", "validation");
                        Directory.CreateDirectory(root);
                        var report = Path.Combine(root, "rite-window-check.txt");
                        try { await live.CheckRiteWindowAsync(new nint(hwnd), pid, title, report, args.Contains("--snapshot")); app.Shutdown(0); }
                        catch (Exception ex) { File.AppendAllText(report, ex.ToString()); app.Shutdown(1); }
                        return;
                    }
                    await live.EnableFieldTest(new nint(hwnd), pid, title);
                    if (playMode) await live.EnterVerifiedFieldOverlayAsync();
                };
            }
            return app.Run(live);
        }
        var window = new MainWindow();
        app.MainWindow = window;
        if (args.Contains("--smoke-test", StringComparer.Ordinal))
        {
            try
            {
                var report = window.RunSmokeTest();
                var root = RepositoryPaths.FindRoot();
                Directory.CreateDirectory(Path.Combine(root, "local", "validation"));
                File.WriteAllText(Path.Combine(root, "local", "validation", "host-smoke.txt"), report);
                window.Close();
                return 0;
            }
            catch (Exception ex)
            {
                var root = RepositoryPaths.FindRoot();
                Directory.CreateDirectory(Path.Combine(root, "local", "validation"));
                File.WriteAllText(Path.Combine(root, "local", "validation", "host-smoke.txt"), ex.ToString());
                window.Close();
                return 1;
            }
        }
        return app.Run(window);
    }

    private void InstallTheme()
    {
        Resources[SystemColors.WindowBrushKey] = Palette.Panel;
        Resources[SystemColors.WindowTextBrushKey] = Palette.Text;
        Resources[SystemColors.ControlBrushKey] = Palette.Panel;
        Resources[SystemColors.ControlTextBrushKey] = Palette.Text;
        var button = new Style(typeof(Button));
        button.Setters.Add(new Setter(Control.BackgroundProperty, Palette.Button));
        button.Setters.Add(new Setter(Control.ForegroundProperty, Palette.Text));
        button.Setters.Add(new Setter(Control.BorderBrushProperty, Palette.Line));
        button.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1)));
        button.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(12, 7, 12, 7)));
        button.Setters.Add(new Setter(Control.MarginProperty, new Thickness(0, 0, 8, 8)));
        button.Setters.Add(new Setter(Control.FontSizeProperty, 14.0));
        Resources[typeof(Button)] = button;
        var textbox = new Style(typeof(TextBox));
        textbox.Setters.Add(new Setter(Control.BackgroundProperty, Palette.Input));
        textbox.Setters.Add(new Setter(Control.ForegroundProperty, Palette.Text));
        textbox.Setters.Add(new Setter(Control.BorderBrushProperty, Palette.Line));
        textbox.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(8, 6, 8, 6)));
        textbox.Setters.Add(new Setter(Control.FontSizeProperty, 14.0));
        textbox.Setters.Add(new Setter(Control.MarginProperty, new Thickness(0, 0, 0, 10)));
        Resources[typeof(TextBox)] = textbox;
        var combo = new Style(typeof(ComboBox));
        combo.Setters.Add(new Setter(Control.BackgroundProperty, Palette.Input));
        combo.Setters.Add(new Setter(Control.ForegroundProperty, Brushes.Black));
        combo.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(7, 5, 7, 5)));
        combo.Setters.Add(new Setter(Control.FontSizeProperty, 14.0));
        combo.Setters.Add(new Setter(Control.MarginProperty, new Thickness(0, 0, 0, 10)));
        Resources[typeof(ComboBox)] = combo;
        var tabs = new Style(typeof(TabControl)); tabs.Setters.Add(new Setter(Control.BackgroundProperty, Palette.Background)); tabs.Setters.Add(new Setter(Control.BorderBrushProperty, Palette.Line)); tabs.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(12))); Resources[typeof(TabControl)] = tabs;
        var tab = new Style(typeof(TabItem)); tab.Setters.Add(new Setter(Control.BackgroundProperty, Palette.Input)); tab.Setters.Add(new Setter(Control.ForegroundProperty, Palette.Muted)); tab.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(18, 10, 18, 10)));
        var border = new FrameworkElementFactory(typeof(Border)); border.Name = "TabBorder"; border.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent }); border.SetValue(Border.BorderBrushProperty, Palette.Line); border.SetValue(Border.BorderThicknessProperty, new Thickness(1)); border.SetValue(Border.PaddingProperty, new Thickness(18, 10, 18, 10));
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter)); presenter.SetValue(ContentPresenter.ContentSourceProperty, "Header"); presenter.SetValue(ContentPresenter.RecognizesAccessKeyProperty, true); border.AppendChild(presenter);
        var template = new ControlTemplate(typeof(TabItem)) { VisualTree = border }; var selected = new Trigger { Property = TabItem.IsSelectedProperty, Value = true }; selected.Setters.Add(new Setter(Control.BackgroundProperty, Palette.Panel)); selected.Setters.Add(new Setter(Control.ForegroundProperty, Palette.Blue)); template.Triggers.Add(selected); tab.Setters.Add(new Setter(Control.TemplateProperty, template)); Resources[typeof(TabItem)] = tab;
        var list = new Style(typeof(ListBox)); list.Setters.Add(new Setter(Control.BackgroundProperty, Palette.Input)); list.Setters.Add(new Setter(Control.ForegroundProperty, Palette.Text)); list.Setters.Add(new Setter(Control.BorderBrushProperty, Palette.Line)); Resources[typeof(ListBox)] = list;
    }
}

internal static class Palette
{
    internal static readonly SolidColorBrush Background = Brush("#070A10");
    internal static readonly SolidColorBrush Panel = Brush("#111B29");
    internal static readonly SolidColorBrush Input = Brush("#0A111C");
    internal static readonly SolidColorBrush Button = Brush("#1B2B40");
    internal static readonly SolidColorBrush Text = Brush("#EDF1F6");
    internal static readonly SolidColorBrush Muted = Brush("#B0BAC9");
    internal static readonly SolidColorBrush Blue = Brush("#A7C7F0");
    internal static readonly SolidColorBrush Line = Brush("#334255");
    internal static readonly SolidColorBrush Gold = Brush("#DFBD83");
    internal static SolidColorBrush Brush(string color)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        brush.Freeze();
        return brush;
    }
}

internal static class RepositoryPaths
{
    internal static string FindRoot()
    {
        foreach (var start in new[] { AppContext.BaseDirectory, Environment.CurrentDirectory })
        {
            var folder = new DirectoryInfo(start);
            while (folder is not null)
            {
                if (File.Exists(Path.Combine(folder.FullName, "AGENTS.md")) && Directory.Exists(Path.Combine(folder.FullName, "openspec")))
                    return folder.FullName;
                folder = folder.Parent;
            }
        }
        return Environment.CurrentDirectory;
    }
}
