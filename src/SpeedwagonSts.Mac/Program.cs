using System.Globalization;
using SpeedwagonSts.Client.Core;
using SpeedwagonSts.Client.Core.Local;

// Command-line checks and engine helpers report errors to the calling process. Letting
// an exception escape Main would abort the app host and open macOS Crash Reporter.
try
{
    if (args is ["--supervise", _, ..]) return await MacEngines.RunChild(args);
    if (args is ["--test-access"])
    {
        SmokeTests.AccessComponent();
        return 0;
    }
    if (args is ["--test"])
    {
        await SmokeTests.BasicAsync();
        return 0;
    }
    if (args is ["--test-languages"])
    {
        await SmokeTests.LanguagesAsync();
        return 0;
    }
    if (args is ["--test-dialogue"])
    {
        await SmokeTests.DialogueAsync();
        return 0;
    }
    if (args is ["--test-local", ..])
    {
        await SmokeTests.LocalAsync(args.Contains("--install"));
        return 0;
    }

    var language = AppSettings.PeekUiLanguage();
    if (language is "en" or "ko")
        CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
    new MacClient().Run();
    return 0;
}
catch (OperationCanceledException)
{
    Console.Error.WriteLine("Speedwagon STS · operation cancelled or timed out.");
    return 2;
}
catch (Exception e)
{
    Console.Error.WriteLine($"Speedwagon STS · {e}");
    return 1;
}
