// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// 「关于」页视图；逻辑在 AboutPageViewModel（含嵌入的环境检测）。

using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace RePKG.Gui.Views
{
    public sealed partial class AboutPage : UserControl
    {
        public AboutPage() => AvaloniaXamlLoader.Load(this);
    }
}
