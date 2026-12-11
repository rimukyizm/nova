using System;
using System.Linq;
using Nova.Services;
using Velopack;

namespace Nova;

public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // Velopack kurulum/güncelleme kancaları her şeyden önce çalışmalı.
        VelopackApp.Build()
            .OnBeforeUninstallFastCallback(_ => StartupService.Set(false))
            .Run();

        var renderTarget = GetArg(args, "--render");
        if (renderTarget == null && !SingleInstance.TryAcquire())
        {
            SingleInstance.SignalExisting();
            return;
        }

        try
        {
            var app = new App
            {
                StartHidden = args.Contains("--background"),
                ResumePresence = args.Contains("--resume"),
                RenderTarget = renderTarget,
                RenderPage = GetArg(args, "--page") ?? "studio",
            };
            app.InitializeComponent();
            app.Run();
        }
        finally
        {
            SingleInstance.Release();
        }
    }

    private static string? GetArg(string[] args, string name)
    {
        var index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }
}
