# 合成测试素材（Fixtures）

这两个文件由开发者本机的 FFmpeg 生成后提交，测试只读取、不生成，保证离线/CI 可复现。
生成命令（FFmpeg 9.0.2-full_build，任意带 libx264 / libvorbis 的构建均可）：

```bash
# 1 秒 320x240 30fps H.264 视频，无音轨（用于验证"视频轨直通复制"）
ffmpeg -y -f lavfi -i testsrc=size=320x240:rate=30 -t 1 \
       -c:v libx264 -preset ultrafast -pix_fmt yuv420p -an sample-video.mp4

# 1 秒 48kHz 单声道 Vorbis 音频（用于验证"解码 → 重采样 → AAC 编码"）
ffmpeg -y -f lavfi -i sine=frequency=440:sample_rate=48000 -t 1 \
       -c:a libvorbis -q:a 2 sample-audio.ogg
```

体积（均远小于 40 KB，可直接进仓库）：

| 文件 | 字节 | 说明 |
| --- | ---: | --- |
| sample-video.mp4 | 21,656 | H.264 High，320x240，30fps，1.0s，无音轨 |
| sample-audio.ogg | 5,366 | Vorbis，48 kHz 单声道，1.0s |
