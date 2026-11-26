// FG8: best-effort crash logging for anything Game1's own Update/Draw try/catch can't cover —
// an exception thrown on another thread (background tasks) or during Initialize()/LoadContent()
// before the game loop (and ErrorScreen) exist. These hooks can only log, not recover: by the
// time AppDomain.UnhandledException fires the process is already terminating.
AppDomain.CurrentDomain.UnhandledException += (_, e) =>
{
    if (e.ExceptionObject is Exception ex)
        Myria.Mono.Services.CrashLogService.Write("Unhandled (AppDomain)", ex);
};
TaskScheduler.UnobservedTaskException += (_, e) =>
{
    Myria.Mono.Services.CrashLogService.Write("Unobserved background task", e.Exception);
    e.SetObserved();
};

try
{
    using var game = new Myria.Mono.Game1();
    game.Run();
}
catch (Exception ex)
{
    // Reached only for a failure before Game1's own Update/Draw try/catch is active (its
    // constructor, Initialize(), LoadContent()) or a double-fault inside ErrorScreen itself —
    // there's no window left to show anything in, so this is a log-and-exit fallback, mirroring
    // Wpf's Window_InitError always terminating the app.
    string path = Myria.Mono.Services.CrashLogService.Write("Startup", ex);
    Console.Error.WriteLine("Myria failed to start.");
    Console.Error.WriteLine(ex);
    if (path.Length > 0) Console.Error.WriteLine($"Crash log saved to: {path}");
    Environment.Exit(1);
}
