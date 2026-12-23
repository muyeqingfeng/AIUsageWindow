// 可复用配额卡片列表控件后置代码。
using System.Windows.Controls;

namespace QuotaLens.App.Controls;

/// <summary>
/// 展示全部服务商配额卡片、进度条时间刻度线与状态提示。
/// </summary>
public partial class QuotaCardListControl : UserControl
{
    /// <summary>
    /// 初始化配额卡片列表控件。
    /// </summary>
    public QuotaCardListControl()
    {
        InitializeComponent();
    }
}
