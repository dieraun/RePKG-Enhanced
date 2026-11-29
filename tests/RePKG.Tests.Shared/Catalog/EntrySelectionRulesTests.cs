// 依据 src/RePKG.Shared/Catalog/EntrySelectionRules.cs 的实际语义编写。
// 注意：源码里的枚举是 Media / All / None（不是任务书提到的 TexturesOnly / NoMaterialJson）；
// Media 默认只选中 materials/**/*.tex、sounds/ 下的音频、成品媒体（png/gif/jpg/jpeg/webp/mp4）；
// materials/**/*.json 仅在 includeMaterialJson=true 时选中；其余（含 textures/**/*.tex）默认不选。

using RePKG.Shared.Catalog;
using Xunit;

namespace RePKG.Tests.Shared.Catalog
{
    public class EntrySelectionRulesTests
    {
        [Theory]
        // Media：材质贴图默认选中
        [InlineData("materials/wood.tex", DefaultSelectionMode.Media, false, true)]
        [InlineData("materials/sub/dir/wood.tex", DefaultSelectionMode.Media, false, true)]
        [InlineData("MATERIALS/WOOD.TEX", DefaultSelectionMode.Media, false, true)]
        // Media：textures/ 下的 .tex 不是源码定义的默认选中集合
        [InlineData("textures/raw.tex", DefaultSelectionMode.Media, false, false)]
        // Media：成品媒体按扩展名选中，与所在目录无关
        [InlineData("textures/raw.png", DefaultSelectionMode.Media, false, true)]
        [InlineData("pictures/raw.jpg", DefaultSelectionMode.Media, false, true)]
        [InlineData("pictures/raw.gif", DefaultSelectionMode.Media, false, true)]
        [InlineData("movies/clip.mp4", DefaultSelectionMode.Media, false, true)]
        // Media：只认 sounds/ 下的音频
        [InlineData("sounds/click.ogg", DefaultSelectionMode.Media, false, true)]
        [InlineData("sounds/click.wav", DefaultSelectionMode.Media, false, true)]
        [InlineData("sounds/click.bin", DefaultSelectionMode.Media, false, false)]
        [InlineData("other/click.ogg", DefaultSelectionMode.Media, false, false)]
        // Media：材质 JSON 默认不选，includeMaterialJson=true 才选
        [InlineData("materials/wood.json", DefaultSelectionMode.Media, false, false)]
        [InlineData("materials/sub/wood.json", DefaultSelectionMode.Media, false, false)]
        [InlineData("materials/wood.json", DefaultSelectionMode.Media, true, true)]
        [InlineData("materials/sub/wood.json", DefaultSelectionMode.Media, true, true)]
        // Media：其他条目默认不选
        [InlineData("models/chair.mdl", DefaultSelectionMode.Media, false, false)]
        [InlineData("shaders/basic.frag", DefaultSelectionMode.Media, false, false)]
        [InlineData("scene.json", DefaultSelectionMode.Media, false, false)]
        [InlineData("bin/other.bin", DefaultSelectionMode.Media, false, false)]
        // All：一切选中，与 includeMaterialJson 无关
        [InlineData("textures/raw.tex", DefaultSelectionMode.All, false, true)]
        [InlineData("materials/wood.json", DefaultSelectionMode.All, false, true)]
        [InlineData("bin/other.bin", DefaultSelectionMode.All, false, true)]
        // None：一切不选
        [InlineData("materials/wood.tex", DefaultSelectionMode.None, false, false)]
        [InlineData("materials/wood.json", DefaultSelectionMode.None, true, false)]
        [InlineData("textures/raw.png", DefaultSelectionMode.None, true, false)]
        public void IsSelectedByDefault_MatchesModeTable(
            string path,
            DefaultSelectionMode mode,
            bool includeMaterialJson,
            bool expected)
        {
            Assert.Equal(expected, EntrySelectionRules.IsSelectedByDefault(path, mode, includeMaterialJson));
        }

        [Fact]
        public void IsSelectedByDefault_AcceptsBackslashSeparatorsAndLeadingSlash()
        {
            Assert.True(EntrySelectionRules.IsSelectedByDefault(@"materials\wood.tex", DefaultSelectionMode.Media));
            Assert.True(EntrySelectionRules.IsSelectedByDefault("/materials/wood.tex", DefaultSelectionMode.Media));
            Assert.True(EntrySelectionRules.IsSelectedByDefault(@"materials\wood.json", DefaultSelectionMode.Media, true));
        }

        [Fact]
        public void IsSelectedByDefault_HandlesNullOrEmptyPaths()
        {
            // All/None 在路径判空之前就返回，所以 null 也分别得到 true/false
            Assert.True(EntrySelectionRules.IsSelectedByDefault(null, DefaultSelectionMode.All));
            Assert.False(EntrySelectionRules.IsSelectedByDefault(null, DefaultSelectionMode.None));
            Assert.False(EntrySelectionRules.IsSelectedByDefault(null, DefaultSelectionMode.Media));
            Assert.False(EntrySelectionRules.IsSelectedByDefault("   ", DefaultSelectionMode.Media));
        }

        [Theory]
        // 源码当前语义：缺省/无法识别 -> All（保持旧行为）；只有显式 media/none 才改变默认
        [InlineData(null, DefaultSelectionMode.All)]
        [InlineData("", DefaultSelectionMode.All)]
        [InlineData("   ", DefaultSelectionMode.All)]
        [InlineData("media", DefaultSelectionMode.Media)]
        [InlineData("MEDIA", DefaultSelectionMode.Media)]
        [InlineData("all", DefaultSelectionMode.All)]
        [InlineData(" ALL ", DefaultSelectionMode.All)]
        [InlineData("none", DefaultSelectionMode.None)]
        [InlineData("textures", DefaultSelectionMode.All)]
        public void ParseMode_NormalizesToKnownModes(string? value, DefaultSelectionMode expected)
        {
            Assert.Equal(expected, EntrySelectionRules.ParseMode(value));
        }

        [Theory]
        [InlineData(DefaultSelectionMode.Media, "media")]
        [InlineData(DefaultSelectionMode.All, "all")]
        [InlineData(DefaultSelectionMode.None, "none")]
        public void ToSettingValue_RoundTripsThroughParseMode(DefaultSelectionMode mode, string expected)
        {
            Assert.Equal(expected, EntrySelectionRules.ToSettingValue(mode));
            Assert.Equal(mode, EntrySelectionRules.ParseMode(expected));
        }
    }
}
