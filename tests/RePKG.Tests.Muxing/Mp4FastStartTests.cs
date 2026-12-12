// MP4 moov 前置（faststart）纯托管重排的单元测试：不依赖 av*.dll。
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;
using RePKG.Muxing;
using Xunit;

namespace RePKG.Tests.Muxing
{
    public sealed class Mp4FastStartTests : IDisposable
    {
        private readonly string _root;

        public Mp4FastStartTests()
        {
            _root = Path.Combine(Path.GetTempPath(), "repkg-faststart-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
        }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(_root))
                    Directory.Delete(_root, true);
            }
            catch (IOException)
            {
            }
        }

        [Fact]
        public void TryRelocate_MovesMoovBeforeMdatAndPatchesStcoOffsets()
        {
            var path = Path.Combine(_root, "stco.mp4");
            var ftyp = Box("ftyp", new byte[] { 0x6D, 0x70, 0x34, 0x32, 0, 0, 0, 0 });
            var mdat = Box("mdat", new byte[16]);
            // 原始布局 ftyp + mdat + moov，stco 指向 mdat 的第一个数据字节。
            var originalOffset = (uint)(ftyp.Length + 8);
            var moov = MoovWithStco(originalOffset, wide: false, out var moovSize);

            File.WriteAllBytes(path, Concat(ftyp, mdat, moov));

            Assert.True(Mp4FastStart.TryRelocate(path, out var error), error);

            var bytes = File.ReadAllBytes(path);
            var boxes = ReadTopLevel(bytes);

            Assert.Equal(new[] { "ftyp", "moov", "mdat" }, new List<string>(boxes.Keys));
            Assert.Equal((uint)(originalOffset + moovSize), ReadStcoEntry(bytes, boxes["moov"], wide: false));
        }

        [Fact]
        public void TryRelocate_PatchesCo64Offsets()
        {
            var path = Path.Combine(_root, "co64.mp4");
            var ftyp = Box("ftyp", new byte[] { 0x6D, 0x70, 0x34, 0x32, 0, 0, 0, 0 });
            var mdat = Box("mdat", new byte[16]);
            var originalOffset = (uint)(ftyp.Length + 8);
            var moov = MoovWithStco(originalOffset, wide: true, out var moovSize);

            File.WriteAllBytes(path, Concat(ftyp, mdat, moov));

            Assert.True(Mp4FastStart.TryRelocate(path, out var error), error);

            var bytes = File.ReadAllBytes(path);
            var boxes = ReadTopLevel(bytes);

            Assert.Equal(new[] { "ftyp", "moov", "mdat" }, new List<string>(boxes.Keys));
            Assert.Equal((uint)(originalOffset + moovSize), ReadStcoEntry(bytes, boxes["moov"], wide: true));
        }

        [Fact]
        public void TryRelocate_LeavesFileUntouchedWhenMoovAlreadyFirst()
        {
            var path = Path.Combine(_root, "already.mp4");
            var ftyp = Box("ftyp", new byte[] { 0x6D, 0x70, 0x34, 0x32, 0, 0, 0, 0 });
            var moov = MoovWithStco(0, wide: false, out _);
            var mdat = Box("mdat", new byte[] { 1, 2, 3, 4 });
            File.WriteAllBytes(path, Concat(ftyp, moov, mdat));
            var before = File.ReadAllBytes(path);

            Assert.True(Mp4FastStart.TryRelocate(path, out var error), error);
            Assert.Equal(before, File.ReadAllBytes(path));
        }

        [Fact]
        public void TryRelocate_RejectsFragmentedMp4WithoutTouchingFile()
        {
            var path = Path.Combine(_root, "fragmented.mp4");
            var ftyp = Box("ftyp", new byte[] { 0x6D, 0x70, 0x34, 0x32, 0, 0, 0, 0 });
            var moof = Box("moof", new byte[8]);
            var mdat = Box("mdat", new byte[8]);
            var moov = MoovWithStco(0, wide: false, out _);
            File.WriteAllBytes(path, Concat(ftyp, mdat, moof, moov));
            var before = File.ReadAllBytes(path);

            Assert.False(Mp4FastStart.TryRelocate(path, out var error));
            Assert.Contains("moof", error);
            Assert.Equal(before, File.ReadAllBytes(path));
        }

        [Fact]
        public void TryRelocate_RejectsTrailingGarbageWithoutTouchingFile()
        {
            var path = Path.Combine(_root, "garbage.mp4");
            var ftyp = Box("ftyp", new byte[] { 0x6D, 0x70, 0x34, 0x32, 0, 0, 0, 0 });
            var mdat = Box("mdat", new byte[16]);
            var moov = MoovWithStco((uint)(ftyp.Length + 8), wide: false, out _);
            File.WriteAllBytes(path, Concat(ftyp, mdat, moov, new byte[] { 0, 1, 2 }));
            var before = File.ReadAllBytes(path);

            Assert.False(Mp4FastStart.TryRelocate(path, out var error));
            Assert.Contains("字节", error);
            Assert.Equal(before, File.ReadAllBytes(path));
        }

        private static byte[] MoovWithStco(uint offset, bool wide, out long moovSize)
        {
            // stco/co64 payload：version+flags(4) + entry_count(4) + 1 个条目。
            var stcoPayload = new byte[wide ? 20 : 16];
            BinaryPrimitives.WriteInt32BigEndian(stcoPayload.AsSpan(4), 1);
            if (wide)
                BinaryPrimitives.WriteUInt64BigEndian(stcoPayload.AsSpan(8), offset);
            else
                BinaryPrimitives.WriteUInt32BigEndian(stcoPayload.AsSpan(8), offset);
            var stbl = Box("stbl", Box(wide ? "co64" : "stco", stcoPayload));
            var moov = Box("moov", Box("trak", Box("mdia", Box("minf", stbl))));
            moovSize = moov.Length;

            return moov;
        }

        private static uint ReadStcoEntry(byte[] bytes, long moovOffset, bool wide)
        {
            var index = bytes.AsSpan((int)moovOffset).IndexOf(Encoding.ASCII.GetBytes(wide ? "co64" : "stco"));
            Assert.True(index > 0, "重排后的文件里找不到 stco/co64。");
            var payload = (int)moovOffset + index + 4;
            Assert.Equal(1, BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(payload + 4)));
            var value = wide
                ? BinaryPrimitives.ReadUInt64BigEndian(bytes.AsSpan(payload + 8))
                : BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(payload + 8));

            return (uint)value;
        }

        private static byte[] Box(string type, byte[] payload)
        {
            var result = new byte[8 + payload.Length];
            BinaryPrimitives.WriteInt32BigEndian(result, result.Length);
            for (var i = 0; i < 4; i++)
                result[4 + i] = (byte)type[i];
            payload.CopyTo(result, 8);

            return result;
        }

        private static byte[] Concat(params byte[][] parts)
        {
            var total = 0;
            foreach (var part in parts)
                total += part.Length;

            var result = new byte[total];
            var offset = 0;
            foreach (var part in parts)
            {
                part.CopyTo(result, offset);
                offset += part.Length;
            }

            return result;
        }

        private static Dictionary<string, long> ReadTopLevel(byte[] bytes)
        {
            var result = new Dictionary<string, long>();
            var offset = 0L;
            while (offset + 8 <= bytes.Length)
            {
                var size = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan((int)offset));
                var type = Encoding.ASCII.GetString(bytes, (int)offset + 4, 4);
                result[type] = offset;
                if (size <= 0)
                    break;
                offset += size;
            }

            return result;
        }
    }
}
