namespace MultiLauncher;

// Ninfer 卡2 右上只读引擎铭牌专用面板（DEC-260 / DEC-262；BUG-096 后从外部 Paint 事件改为子类自绘）。
// 文本存进 BadgeText 属性并在 OnPaint 里紧跟 base.OnPaint 画完圆角底框后直接画出，不依赖外部缓存或 Paint 事件链。
sealed class EngineBadgePanel : RoundedPanel
{
    public string BadgeText = "";
    public Color TextColor = UiTheme.TextMuted;

    public EngineBadgePanel()
    {
        Radius = 8;
        Backdrop = UiTheme.Card;
        FillColor = UiTheme.Input;
        BorderColor = UiTheme.Border;
        Cursor = Cursors.Default;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (BadgeText.Length == 0) return;
        TextRenderer.DrawText(e.Graphics, BadgeText, Font, ClientRectangle, TextColor,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }
}
