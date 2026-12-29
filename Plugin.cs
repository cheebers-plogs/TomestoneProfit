using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using System.Net.Http;
using TomestoneProfit.Services;
using TomestoneProfit.Windows;

namespace TomestoneProfit;

public sealed class Plugin : IDalamudPlugin
{
    public string Name => "Tomestone Profit";

    private const string Command = "/tomestones";

    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly ICommandManager _commands;
    private readonly IChatGui _chat;
    private readonly SpecialShopCatalogService _catalog;
    private readonly WindowSystem _windowSystem = new("Tomestone Profit");
    private readonly MainWindow _mainWindow;
    private readonly HttpClient _http;

    public Plugin(IDalamudPluginInterface pluginInterface, IDataManager dataManager, ICommandManager commandManager, IPlayerState playerState, IChatGui chat)
    {
        _pluginInterface = pluginInterface;
        _commands = commandManager;
        _chat = chat;

        var config = _pluginInterface.GetPluginConfig() as PluginConfiguration ?? new PluginConfiguration();

        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("TomestoneProfit/1.0 (Dalamud plugin)");

        _catalog = new SpecialShopCatalogService(dataManager);
        var universalis = new UniversalisService(_http);
        var scan = new ScanService(_catalog, universalis);

        _mainWindow = new MainWindow(scan, config, () => _pluginInterface.SavePluginConfig(config), playerState);
        _windowSystem.AddWindow(_mainWindow);

        _pluginInterface.UiBuilder.Draw += _windowSystem.Draw;
        _pluginInterface.UiBuilder.OpenConfigUi += ToggleUi;
        _pluginInterface.UiBuilder.OpenMainUi += ToggleUi;

        _commands.AddHandler(Command, new CommandInfo(OnCommand)
        {
            HelpMessage = "Open the Tomestone Profit window. Append 'debug' to dump shop data to chat.",
            ShowInHelp = true,
        });
    }

    private void OnCommand(string command, string args)
    {
        if (args.Trim().Equals("debug", StringComparison.OrdinalIgnoreCase))
            _catalog.DebugDump(_chat);
        else
            ToggleUi();
    }

    private void ToggleUi() => _mainWindow.Toggle();

    public void Dispose()
    {
        _commands.RemoveHandler(Command);
        _pluginInterface.UiBuilder.Draw -= _windowSystem.Draw;
        _pluginInterface.UiBuilder.OpenConfigUi -= ToggleUi;
        _pluginInterface.UiBuilder.OpenMainUi -= ToggleUi;
        _http.Dispose();
    }
}