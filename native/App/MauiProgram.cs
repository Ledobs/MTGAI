namespace DeckLab.Client;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp() => MauiApp.CreateBuilder().UseMauiApp<App>()
#if ANDROID
        .ConfigureMauiHandlers(handlers => handlers.AddHandler<CardCamera,CardCameraHandler>())
#endif
        .Build();
}

public sealed class App : Application
{
    public App() => UserAppTheme = AppTheme.Dark;
    protected override Window CreateWindow(IActivationState? activationState)
    {
#if WINDOWS
        if(Environment.GetEnvironmentVariable("REPLENISH_DUEL_TEST") is {} mode &&
            Environment.GetEnvironmentVariable("REPLENISH_FIXTURES") is {} dir && File.Exists(Path.Combine(dir,"oracle.gz")))
            return PlayDesk.Sandbox(dir,mode);
#endif
        var page = new MainPage();
        var window = new Window(page) { Title = Words.T("AppName") };
        window.Resumed += (_, _) => page.Wake();
        window.Stopped += (_, _) => page.Suspend(false);
        window.Destroying += (_, _) => page.Suspend(true);
        return window;
    }
}
