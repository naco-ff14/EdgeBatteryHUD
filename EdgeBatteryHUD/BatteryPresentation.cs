namespace EdgeBatteryHUD;

public enum DisplayPlacement { InformationBar, Overlay }
internal enum BatteryTone { Muted, Normal, Low, Charging }

internal readonly record struct BatteryPresentation(bool Visible, string Label, string Status, BatteryTone Tone)
{
    internal static BatteryPresentation From(BatteryView data, bool canShow, bool preview, bool hideUnknown, int warning)
    {
        if (!canShow) return default;
        if (preview) return new(true, "Edge 60% (DEMO)", "デモ表示：実際の残量ではありません", BatteryTone.Normal);
        if (data.State == ReadingState.Known)
        {
            var charging = data.Power == PowerState.Charging;
            var label = $"Edge {data.Percent}%" + (charging ? " +" : "");
            var tone = charging ? BatteryTone.Charging : data.Percent <= warning ? BatteryTone.Low : BatteryTone.Normal;
            var status = $"{data.Percent}%（{data.Link}{(data.Windows ? " / Windows" : "")}）" + (charging ? " 充電中" : "");
            return new(true, label, status, tone);
        }
        return hideUnknown ? default : new(true, "Edge --", Describe(data), BatteryTone.Muted);
    }

    internal static string Describe(BatteryView data) => data.State switch
    {
        ReadingState.Known => $"{data.Percent}%（{data.Link}{(data.Windows ? " / Windows" : "")}）" +
                              (data.Power == PowerState.Charging ? " 充電中" : ""),
        ReadingState.NotFound => "DualSense Edgeの接続待ち",
        ReadingState.Waiting => "接続済み・残量データ待ち",
        ReadingState.Unavailable => "コントローラーの情報を読み取れません",
        _ => "待機中"
    };
}
