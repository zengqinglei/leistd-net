using Leistd.Notifications.Chats;
using Leistd.Notifications.Definitions;

namespace Leistd.Notifications.Lark.Messages;

// 消息卡片（JSON 1.0 结构）：标题栏颜色表示级别，正文与按钮可缺省；文字一律用 plain_text，不解释 Markdown
internal static class LarkCard
{
    public static object Create(ChatMessage message)
    {
        var elements = new List<object>();
        if (!string.IsNullOrWhiteSpace(message.Text))
        {
            elements.Add(new { tag = "div", text = PlainText(message.Text) });
        }

        if (message.LinkUrl is not null)
        {
            elements.Add(new
            {
                tag = "action",
                actions = new[] { new { tag = "button", type = "primary", text = PlainText(message.ButtonText), url = message.LinkUrl } }
            });
        }

        return new
        {
            config = new { wide_screen_mode = true },
            header = new
            {
                template = message.Urgency == NotificationUrgency.Urgent ? "red" : "blue",
                title = PlainText(message.Title)
            },
            elements
        };
    }

    private static object PlainText(string content) => new { tag = "plain_text", content };
}
