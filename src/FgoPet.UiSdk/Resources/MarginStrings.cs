namespace FgoPet.UiSdk;

/// <summary>Source strings for native Margin entry and recovery controls.</summary>
public static class MarginStrings
{
    private static readonly IReadOnlyDictionary<string, string> Strings = new Dictionary<string, string>
    {
        ["entry.chat"] = "展开对话",
        ["entry.today"] = "今日待办",
        ["entry.focus"] = "专注计时",
        ["entry.autoRead"] = "自动朗读",
        ["entry.settings"] = "设置中心",
        ["entry.hide"] = "隐藏角色",
        ["entry.restore"] = "显示 / 隐藏角色",
        ["entry.packFolder"] = "打开角色包目录",
        ["entry.exit"] = "退出程序",
        ["chat.unavailable"] = "对话窗口暂时无法打开。",
        ["action.retry"] = "重试",
        ["chat.noCharacter"] = "选择角色",
        ["chat.currentCharacter"] = "当前角色",
        ["chat.choose.workspace"] = "选择授权给当前对话的工作区目录",
        ["action.closePanel"] = "关闭面板",
    };

    public static string Get(string key) => Strings[key];
}
