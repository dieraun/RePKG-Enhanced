// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced）
// 「设置」页视图；逻辑全在 SettingsViewModel，这里没有代码。

using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace RePKG.Gui.Views
{
    public sealed partial class SettingsView : UserControl
    {
        public SettingsView() => AvaloniaXamlLoader.Load(this);
    }
}
