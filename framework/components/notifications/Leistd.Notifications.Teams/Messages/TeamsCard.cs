using Leistd.Notifications.Chats;
using Leistd.Notifications.Definitions;

namespace Leistd.Notifications.Teams.Messages;

// Adaptive Card 附件：标题颜色表示级别，正文与按钮可缺省。
// 文字用 RichTextBlock 的 TextRun：TextBlock 会解释 Markdown，通知内容里的用户可控文本不应变成链接
internal static class TeamsCard
{
    public static object CreateAttachment(ChatMessage message)
    {
        var body = new List<object>
        {
            RichText(new
            {
                type = "TextRun",
                text = message.Title,
                size = "Medium",
                weight = "Bolder",
                color = message.Urgency == NotificationUrgency.Urgent ? "Attention" : "Accent"
            })
        };
        // 每行一块：TextRun 里的换行不保证渲染
        body.AddRange((message.Text ?? string.Empty)
            .ReplaceLineEndings("\n")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => RichText(new { type = "TextRun", text = line })));

        var content = new Dictionary<string, object>
        {
            ["$schema"] = "http://adaptivecards.io/schemas/adaptive-card.json",
            ["type"] = "AdaptiveCard",
            ["version"] = "1.4",
            ["body"] = body
        };
        if (message.LinkUrl is not null)
        {
            content["actions"] = new[] { new { type = "Action.OpenUrl", title = message.ButtonText, url = message.LinkUrl } };
        }

        return new { contentType = "application/vnd.microsoft.card.adaptive", content };
    }

    private static object RichText(object run) => new { type = "RichTextBlock", inlines = new[] { run } };
}
