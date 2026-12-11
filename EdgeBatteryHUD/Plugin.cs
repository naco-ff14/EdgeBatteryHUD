using Dalamud.Bindings.ImGui;
using Dalamud.Configuration;
using Dalamud.Game.Command;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using System.Numerics;
using System.Runtime.InteropServices;

namespace EdgeBatteryHUD;

public sealed class EdgeSettings : IPluginConfiguration
{
    public int Version { get; set; } = 1;
    public bool Visible { get; set; } = true;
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
    private readonly BatteryMonitor monitor;
    private readonly EdgeSettings settings;
    private readonly IPluginLog log;
    private bool open, preview, disposed, foreground = true;
    private long lastFocusCheck;
    private ReadingState? lastState;
    private const string Command = "/edgebattery";
    private static readonly string[] Corners = ["左上", "右上", "左下", "右下"];
    private static readonly Vector4 Normal = new(.72f, .95f, .78f, 1);
    private static readonly Vector4 Low = new(1, .40f, .37f, 1);
    private static readonly Vector4 Muted = new(.77f, .79f, .82f, 1);
    private static readonly Vector4 Charging = new(.53f, .86f, 1, 1);

    public Plugin(IDalamudPluginInterface pluginInterface, ICommandManager commandManager, IClientState clientState, IPluginLog pluginLog)
    {
        pi = pluginInterface;
        commands = commandManager;
        client = clientState;
        log = pluginLog;
        settings = pi.GetPluginConfig() as EdgeSettings ?? new EdgeSettings();
        monitor = new BatteryMonitor();
        _ = commands.AddHandler(Command, new CommandInfo(OnCommand) { HelpMessage = "Edge Battery HUD: settings / toggle / on / off" });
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
            default: open = true; break;
        }
    }

    private void Save() => pi.SavePluginConfig(settings);

    private void Draw()
    {
        if (disposed) return;
        if (settings.ForegroundOnly && Environment.TickCount64 - lastFocusCheck >= 250)
        {
            lastFocusCheck = Environment.TickCount64;
            var window = GetForegroundWindow();
            foreground = window != IntPtr.Zero && GetWindowThreadProcessId(window, out uint id) != 0 && id == (uint)Environment.ProcessId;
        }

        var canShow = !settings.ForegroundOnly || foreground;
        monitor.SetActive(canShow && ((client.IsLoggedIn && settings.Visible) || open));
        var data = monitor.Current;
        if (data.State != lastState && canShow)
        {
            lastState = data.State;
            log.Debug("[EdgeBatteryHUD] Read state: {State}; transport: {Link}.", data.State, data.Link);
        }

        if (open) DrawSettings(data);
        if (!canShow || (!(client.IsLoggedIn && settings.Visible) && !(open && preview))) return;
        var example = open && preview ? new BatteryView(ReadingState.Known, LinkKind.Bluetooth, 60) : data;
        if (example.State != ReadingState.Known && settings.HideWhenUnknown) return;
        DrawHud(example, open && preview);
    }

    private void DrawHud(BatteryView view, bool isPreview)
    {
        var v = ImGui.GetMainViewport();
        if (v.Size.X < 120 || v.Size.Y < 90) return;
        var has = view.State == ReadingState.Known;
        var suffix = view.Power == PowerState.Charging ? " +" : "";
        var text = isPreview ? "Edge 60% (DEMO)" : has ? $"Edge {view.Percent}%{suffix}" : "Edge --";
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
        var color = !has ? Muted : view.Power == PowerState.Charging ? Charging : view.Percent <= settings.Warning ? Low : Normal;
        var tint = ImGui.ColorConvertFloat4ToU32(color);
        d.AddRectFilled(p, q, 0xe41c1d26, 6f);
        d.AddRectFilled(p + new Vector2(8, height - 5), p + new Vector2(width - 8, height - 3), 0xff4b4651, 1f);
        if (has && view.Percent > 0)
            d.AddRectFilled(p + new Vector2(8, height - 5), p + new Vector2(8 + (width - 16) * view.Percent / 100f, height - 3), tint, 1f);
        d.AddText(p + new Vector2(10, 4), tint, text);
    }

    private void DrawSettings(BatteryView v)
    {
        ImGui.SetNextWindowSize(new Vector2(390, 335), ImGuiCond.FirstUseEver);
        var draw = ImGui.Begin("Edge Battery HUD##EdgeSettings", ref open, ImGuiWindowFlags.NoCollapse);
        try
        {
            if (!draw) return;
            var changed = false;
            bool on = settings.Visible, fg = settings.ForegroundOnly, hide = settings.HideWhenUnknown;
            int corner = Math.Clamp(settings.Corner, 0, 3), x = settings.OffsetX, y = settings.OffsetY, low = settings.Warning;
            if (ImGui.Checkbox("残量を表示", ref on)) { settings.Visible = on; changed = true; }
            if (ImGui.Checkbox("手前にあるFF14にだけ表示", ref fg)) { settings.ForegroundOnly = fg; changed = true; }
            if (ImGui.Checkbox("残量が読めないときは非表示", ref hide)) { settings.HideWhenUnknown = hide; changed = true; }
            if (ImGui.BeginCombo("表示位置", Corners[corner]))
            {
                for (var i = 0; i < Corners.Length; i++)
                    if (ImGui.Selectable(Corners[i], corner == i)) { settings.Corner = i; changed = true; }
                ImGui.EndCombo();
            }
            if (ImGui.SliderInt("左右の余白", ref x, 0, 500)) { settings.OffsetX = x; changed = true; }
            if (ImGui.SliderInt("上下の余白", ref y, 0, 500)) { settings.OffsetY = y; changed = true; }
            if (ImGui.SliderInt("赤くする残量", ref low, 0, 50)) { settings.Warning = low; changed = true; }
            _ = ImGui.Checkbox("デモ表示（配置確認用）", ref preview);
            ImGui.Separator();
            var status = v.State switch
            {
                ReadingState.Known => $"{v.Percent}%（{v.Link}{(v.Windows ? " / Windows" : "")}）",
                ReadingState.NotFound => "DualSense Edgeの接続待ち",
                ReadingState.Waiting => "接続済み・残量データ待ち",
                ReadingState.Unavailable => "コントローラーの情報を読み取れません",
                _ => "待機中"
            };
            ImGui.TextUnformatted("状態： " + status);
            ImGui.TextWrapped("Bluetoothの接続状態によっては残量が送られません。入力方式の切り替えは行いません。");
            if (changed) Save();
        }
        finally { ImGui.End(); }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        pi.UiBuilder.Draw -= Draw;
        pi.UiBuilder.OpenConfigUi -= Open;
        pi.UiBuilder.OpenMainUi -= Open;
        _ = commands.RemoveHandler(Command);
        monitor.Dispose();
    }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint process);
}