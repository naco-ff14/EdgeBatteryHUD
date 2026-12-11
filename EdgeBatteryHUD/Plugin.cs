using Dalamud.Bindings.ImGui;
using Dalamud.Configuration;
using Dalamud.Game.Command;
using Dalamud.Game.Gui.Dtr;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using System.Numerics;
using System.Runtime.InteropServices;

namespace EdgeBatteryHUD;

public sealed class EdgeSettings : IPluginConfiguration
{
    public int Version { get; set; } = 1;
    public bool Visible { get; set; } = true;
    public DisplayPlacement Placement { get; set; } = DisplayPlacement.InformationBar;
    public bool ForegroundOnly { get; set; } = true;
    public bool HideWhenUnknown { get; set; } = false;
    public int Corner { get; set; } = 0;
    public int OffsetX { get; set; } = 16;
    public int OffsetY { get; set; } = 18;
    public int Warning { get; set; } = 20;
}

public sealed class Plugin : IDalamudPlugin
{
    private readonly IDalamudPluginInterface pi;
    private readonly ICommandManager commands;
    private readonly IClientState client;
    private readonly IFramework framework;
    private readonly IDtrBarEntry bar;
    private readonly BatteryMonitor monitor;
    private readonly EdgeSettings settings;
    private readonly IPluginLog log;
    private bool open, preview, disposed, foreground = true;
    private long nextRefresh;
    private ReadingState? lastState;
    private BatteryPresentation lastBar;
    private const string Command = "/edgebattery";
    private const string EntryName = "Edge Battery HUD";
    private static readonly string[] Corners = ["左上", "右上", "左下", "右下"];
    private static readonly string[] Placements = ["Dalamud情報バー", "画面端オーバーレイ"];
    private static readonly BatteryView Demo = new(ReadingState.Known, LinkKind.Bluetooth, 60);
    private bool IsBar => settings.Placement != DisplayPlacement.Overlay;
    private bool CanShow => !settings.ForegroundOnly || foreground;
    private bool ShowDemo => open && preview;

    public Plugin(IDalamudPluginInterface pluginInterface, ICommandManager commandManager, IClientState clientState,
        IPluginLog pluginLog, IFramework gameFramework, IDtrBar dtrBar)
    {
        pi = pluginInterface;
        commands = commandManager;
        client = clientState;
        framework = gameFramework;
        log = pluginLog;
        settings = pi.GetPluginConfig() as EdgeSettings ?? new EdgeSettings();
        bar = dtrBar.Get(EntryName);
        bar.Shown = false;
        bar.OnClick = _ => Open();
        monitor = new BatteryMonitor();
        _ = commands.AddHandler(Command, new CommandInfo(OnCommand) { HelpMessage = "Edge Battery HUD: settings / toggle / on / off" });
        framework.Update += Update;
        pi.UiBuilder.Draw += Draw;
        pi.UiBuilder.OpenConfigUi += Open;
        pi.UiBuilder.OpenMainUi += Open;
    }

    private void Open() => open = true;

    private void OnCommand(string command, string args)
    {
        switch (args.Trim().ToLowerInvariant())
        {
            case "on": settings.Visible = true; Save(); break;
            case "off": settings.Visible = false; Save(); break;
            case "toggle": settings.Visible = !settings.Visible; Save(); break;
            default: Open(); break;
        }
    }

    private void Save() => pi.SavePluginConfig(settings);

    private void Update(IFramework _)
    {
        var now = Environment.TickCount64;
        if (disposed || now < nextRefresh) return;
        nextRefresh = now + 250;

        if (settings.ForegroundOnly)
        {
            var window = GetForegroundWindow();
            foreground = window != IntPtr.Zero && GetWindowThreadProcessId(window, out uint id) != 0 && id == (uint)Environment.ProcessId;
        }

        var visible = client.IsLoggedIn && settings.Visible;
        monitor.SetActive(CanShow && (visible || open));
        var data = monitor.Current;
        if (data.State != lastState && CanShow)
        {
            lastState = data.State;
            log.Debug("[EdgeBatteryHUD] Read state: {State}; transport: {Link}.", data.State, data.Link);
        }

        var current = BatteryPresentation.From(data, IsBar && CanShow && client.IsLoggedIn && (visible || ShowDemo),
            ShowDemo, settings.HideWhenUnknown, settings.Warning);
        if (current == lastBar) return;
        lastBar = current;
        if (!current.Visible) { bar.Shown = false; return; }

        bar.Text = current.Tone == BatteryTone.Low
            ? new SeStringBuilder().AddUiForeground(current.Label, 17).Build()
            : new SeStringBuilder().AddText(current.Label).Build();
        bar.Tooltip = new SeStringBuilder().AddText("DualSense Edge\n" + current.Status + "\nクリックで設定").Build();
        bar.Shown = true;
    }

    private void Draw()
    {
        if (disposed) return;
        var data = monitor.Current;
        if (open) DrawSettings(data);
        if (IsBar) return;
        var presentation = BatteryPresentation.From(data, CanShow && ((client.IsLoggedIn && settings.Visible) || ShowDemo),
            ShowDemo, settings.HideWhenUnknown, settings.Warning);
        if (presentation.Visible) DrawHud(ShowDemo ? Demo : data, presentation);
    }

    private void DrawHud(BatteryView view, BatteryPresentation presentation)
    {
        var v = ImGui.GetMainViewport();
        if (v.Size.X < 120 || v.Size.Y < 90) return;
        var has = view.State == ReadingState.Known;
        var text = presentation.Label;
        // Draw directly, with no input or focus target.
        var d = ImGui.GetForegroundDrawList();
        var font = ImGui.GetFontSize();
        var textW = ImGui.CalcTextSize(text).X;
        var width = Math.Max(108f, textW + 23f);
        var height = font + 15f;
        var corner = Math.Clamp(settings.Corner, 0, 3);
        var mx = Math.Clamp(settings.OffsetX, 0, (int)Math.Max(0, v.Size.X - width));
        var my = Math.Clamp(settings.OffsetY, 0, (int)Math.Max(0, v.Size.Y - height));
        var x = corner % 2 == 0 ? mx : v.Size.X - width - mx;
        var y = corner < 2 ? my : v.Size.Y - height - my;
        var p = v.Pos + new Vector2(x, y);
        var q = p + new Vector2(width, height);
        var color = presentation.Tone switch
        {
            BatteryTone.Low => new Vector4(1, .40f, .37f, 1),
            BatteryTone.Charging => new Vector4(.53f, .86f, 1, 1),
            BatteryTone.Muted => new Vector4(.77f, .79f, .82f, 1),
            _ => new Vector4(.72f, .95f, .78f, 1)
        };
        var tint = ImGui.ColorConvertFloat4ToU32(color);
        d.AddRectFilled(p, q, 0xe41c1d26, 6f);
        d.AddRectFilled(p + new Vector2(8, height - 5), p + new Vector2(width - 8, height - 3), 0xff4b4651, 1f);
        if (has && view.Percent > 0)
            d.AddRectFilled(p + new Vector2(8, height - 5), p + new Vector2(8 + (width - 16) * view.Percent / 100f, height - 3), tint, 1f);
        d.AddText(p + new Vector2(10, 4), tint, text);
    }

    private void DrawSettings(BatteryView v)
    {
        ImGui.SetNextWindowSize(new Vector2(410, 350), ImGuiCond.FirstUseEver);
        var draw = ImGui.Begin("Edge Battery HUD##EdgeSettings", ref open, ImGuiWindowFlags.NoCollapse);
        try
        {
            if (!draw) return;
            var changed = false;
            bool on = settings.Visible, fg = settings.ForegroundOnly, hide = settings.HideWhenUnknown;
            int placement = IsBar ? 0 : 1;
            int corner = Math.Clamp(settings.Corner, 0, 3), x = settings.OffsetX, y = settings.OffsetY, low = settings.Warning;
            if (ImGui.Checkbox("残量を表示", ref on)) { settings.Visible = on; changed = true; }
            if (ImGui.BeginCombo("表示先", Placements[placement]))
            {
                for (var i = 0; i < Placements.Length; i++)
                    if (ImGui.Selectable(Placements[i], placement == i)) { settings.Placement = (DisplayPlacement)i; changed = true; }
                ImGui.EndCombo();
            }
            if (ImGui.Checkbox("手前にあるFF14にだけ表示", ref fg)) { settings.ForegroundOnly = fg; changed = true; }
            if (ImGui.Checkbox("残量が読めないときは非表示", ref hide)) { settings.HideWhenUnknown = hide; changed = true; }
            if (!IsBar)
            {
                if (ImGui.BeginCombo("表示位置", Corners[corner]))
                {
                    for (var i = 0; i < Corners.Length; i++)
                        if (ImGui.Selectable(Corners[i], corner == i)) { settings.Corner = i; changed = true; }
                    ImGui.EndCombo();
                }
                if (ImGui.SliderInt("左右の余白", ref x, 0, 500)) { settings.OffsetX = x; changed = true; }
                if (ImGui.SliderInt("上下の余白", ref y, 0, 500)) { settings.OffsetY = y; changed = true; }
            }
            else
            {
                ImGui.TextWrapped("並び順・表示／非表示は /xlsettings のサーバー情報バーで調整できます。");
            }
            if (ImGui.SliderInt("赤くする残量", ref low, 0, 50)) { settings.Warning = low; changed = true; }
            _ = ImGui.Checkbox("デモ表示（配置確認用）", ref preview);
            ImGui.Separator();
            ImGui.TextUnformatted("状態： " + BatteryPresentation.Describe(v));
            ImGui.TextWrapped("Bluetoothの接続状態によっては残量が送られません。入力方式の切り替えは行いません。");
            if (changed) Save();
        }
        finally { ImGui.End(); }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        framework.Update -= Update;
        pi.UiBuilder.Draw -= Draw;
        pi.UiBuilder.OpenConfigUi -= Open;
        pi.UiBuilder.OpenMainUi -= Open;
        _ = commands.RemoveHandler(Command);
        bar.OnClick = null;
        bar.Remove();
        monitor.Dispose();
    }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint process);
}
