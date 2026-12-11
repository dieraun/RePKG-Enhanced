// 依据 src/RePKG.Shared/Catalog/EntrySelectionRules.cs 的实际语义编写。
// T7 六档：Media 只含成品媒体 + materials/**/*.tex；Recommended = Media + sounds 音频；
// 旧字符串 "media" 解析为 Recommended，新「媒体」写成 "media-only"。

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
        [InlineData("sounds/click.ogg", DefaultSelectionMode.Media, false, false)]
        [InlineData("sounds/click.wav", DefaultSelectionMode.Media, false, false)]
        [InlineData("sounds/click.bin", DefaultSelectionMode.Media, false, false)]
        [InlineData("other/click.ogg", DefaultSelectionMode.Media, false, false)]
        // Media：材质 JSON 默认不选，includeMaterialJson=true 才选
        [InlineData("materials/wood.json", DefaultSelectionMode.Media, false, false)]
        // Recommended：媒体 + 音频
        [InlineData("sounds/click.ogg", DefaultSelectionMode.Recommended, false, true)]
        [InlineData("sounds/sub/click.mp3", DefaultSelectionMode.Recommended, false, true)]
        [InlineData("other/click.ogg", DefaultSelectionMode.Recommended, false, false)]
        [InlineData("materials/wood.tex", DefaultSelectionMode.Recommended, false, true)]
        [InlineData("bin/other.bin", DefaultSelectionMode.Recommended, false, false)]
        // Text / Audio / Other
        [InlineData("scene.json", DefaultSelectionMode.Text, false, true)]
        [InlineData("shaders/basic.frag", DefaultSelectionMode.Text, false, true)]
        [InlineData("models/chair.mdl", DefaultSelectionMode.Text, false, false)]
        [InlineData("sounds/click.ogg", DefaultSelectionMode.Audio, false, true)]
        [InlineData("other/click.ogg", DefaultSelectionMode.Audio, false, false)]
        [InlineData("bin/other.bin", DefaultSelectionMode.Other, false, true)]
        [InlineData("scene.json", DefaultSelectionMode.Other, false, false)]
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
        [InlineData("media", DefaultSelectionMode.Recommended)]
        [InlineData("MEDIA", DefaultSelectionMode.Recommended)]
        [InlineData("media-only", DefaultSelectionMode.Media)]
        [InlineData("recommended", DefaultSelectionMode.Recommended)]
        [InlineData("text", DefaultSelectionMode.Text)]
        [InlineData("audio", DefaultSelectionMode.Audio)]
        [InlineData("other", DefaultSelectionMode.Other)]
        [InlineData("all", DefaultSelectionMode.All)]
        [InlineData(" ALL ", DefaultSelectionMode.All)]
        [InlineData("none", DefaultSelectionMode.None)]
        [InlineData("textures", DefaultSelectionMode.All)]
        public void ParseMode_NormalizesToKnownModes(string? value, DefaultSelectionMode expected)
        {
            Assert.Equal(expected, EntrySelectionRules.ParseMode(value));
        }

        [Theory]
        [InlineData(DefaultSelectionMode.Media, "media-only")]
        [InlineData(DefaultSelectionMode.All, "all")]
        [InlineData(DefaultSelectionMode.None, "none")]
        [InlineData(DefaultSelectionMode.Text, "text")]
        [InlineData(DefaultSelectionMode.Audio, "audio")]
        [InlineData(DefaultSelectionMode.Other, "other")]
        [InlineData(DefaultSelectionMode.Recommended, "media")]
        public void ToSettingValue_UsesCanonicalNames(DefaultSelectionMode mode, string expected)
        {
            Assert.Equal(expected, EntrySelectionRules.ToSettingValue(mode));
        }
    }
}
