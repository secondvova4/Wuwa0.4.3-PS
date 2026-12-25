using SDKServer.Handlers;
using SDKServer.Middleware;

namespace SDKServer;

internal static class Program
{
    private static async Task Main(string[] args)
    {
        Console.Title = "Wuthering Waves | SDK Server";

        WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
        builder.WebHost.ConfigureKestrel(options =>
        {
            options.ListenAnyIP(5500);
        });
        builder.Logging.AddSimpleConsole();

        WebApplication app = builder.Build();
        app.UseMiddleware<NotFoundMiddleware>();

        app.MapGet("/api/login", LoginHandler.Login);
        app.MapGet("/index.json", ConfigHandler.GetBaseConfig);
        app.MapGet("/cbt2_final-pack-Product-sdkon-Development/index.json", ConfigHandler.GetBaseConfig);

        // Маршруты патч-конфигов для 0.4.0
        app.MapGet("/dev/client/Development/0.4.0/Windows/config.json", HotPatchHandler.OnConfigRequest);
        app.MapGet("/dev/client/Development/0.4.0/Windows/KeyList_0.4.0.json", HotPatchHandler.OnKeyListRequest);
        app.MapGet("/dev/client/Development/0.4.0/Windows/client_key/0.4.0/{key}/PakData", HotPatchHandler.OnPakDataRequest);

        await app.RunAsync();
    }
}
