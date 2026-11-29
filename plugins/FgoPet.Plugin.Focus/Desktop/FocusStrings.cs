using FgoPet.Core.Focus;

namespace FgoPet.Plugin.Focus.Desktop;

/// <summary>Chinese source labels for the plugin-owned Margin Focus presentation.</summary>
public static class FocusStrings
{
    private static readonly IReadOnlyDictionary<string, string> Chinese = new Dictionary<string, string>
    {
        ["focus.title"] = "专注计时",
        ["focus.session"] = "自定义专注",
        ["focus.options"] = "自定义时长与轮次",
        ["focus.back"] = "返回",
        ["focus.duration"] = "专注时长",
        ["focus.break"] = "休息时长",
        ["focus.cycles"] = "循环轮数",
        ["focus.minuteUnit"] = "分钟",
        ["focus.start"] = "开始专注",
        ["focus.pause"] = "暂停",
        ["focus.resume"] = "继续",
        ["focus.stop"] = "结束",
        ["focus.running"] = "专注中",
        ["focus.breaking"] = "休息中",
        ["focus.paused"] = "已暂停",
        ["focus.remaining"] = "剩余 {time}",
        ["focus.controls"] = "专注控制",
        ["focus.alreadyActive"] = "{state}。请先继续或结束当前专注会话。",
        ["focus.chooseCharacter"] = "请先选择一个当前角色。",
        ["focus.invalidOptions"] = $"请检查专注时长（{DurationBounds}）、休息时长（1–60 分钟）与轮数（1–12 轮）。",
        ["focus.unavailable"] = "专注功能暂不可用。",
        ["focus.durationRange"] = DurationBounds,
        ["focus.breakRange"] = "1–60 分钟",
        ["focus.cyclesRange"] = "1–12 轮",
        ["focus.quick10"] = "10 分钟",
        ["focus.quick25"] = "25 分钟",
        ["focus.quick50"] = "50 分钟",
    };
    private static string DurationBounds => $"{FocusPreset.MinimumFocusMinutes}–{FocusPreset.MaximumFocusMinutes} 分钟";

    public static string Get(string key) => Chinese[key];
    public static string Title => Get("focus.title");
    public static string Session => Get("focus.session");
    public static string Options => Get("focus.options");
    public static string Back => Get("focus.back");
    public static string Duration => Get("focus.duration");
    public static string Break => Get("focus.break");
    public static string Cycles => Get("focus.cycles");
    public static string MinuteUnit => Get("focus.minuteUnit");
    public static string Start => Get("focus.start");
    public static string Stop => Get("focus.stop");
    public static string Controls => Get("focus.controls");
    public static string Quick10 => Get("focus.quick10");
    public static string Quick25 => Get("focus.quick25");
    public static string Quick50 => Get("focus.quick50");
}
