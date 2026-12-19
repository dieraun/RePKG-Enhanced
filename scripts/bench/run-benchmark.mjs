#!/usr/bin/env node
// Phase 0 基准：合成固定语料（4K DXT5、4K RGBA8888、1024×1024×16 GIF、视频 TEX），
// 通过本地 Release CLI extract --stats 测阶段耗时，并用 PowerShell 读取进程 PeakWorkingSet64。
// 仅写入 artifacts/bench-*（git 忽略目录），不修改产品源码。
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { spawnSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';

const repo = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..', '..');
const corpus = path.join(repo, 'artifacts', 'bench-corpus');
const logs = path.join(repo, 'artifacts', 'bench-logs');
const outputs = path.join(repo, 'artifacts', 'bench-out');
for (const d of [corpus, logs, outputs]) { fs.rmSync(d, { recursive: true, force: true }); fs.mkdirSync(d, { recursive: true }); }

const i32 = (v) => { const b = Buffer.alloc(4); b.writeInt32LE(v | 0); return b; };
const u32 = (v) => { const b = Buffer.alloc(4); b.writeUInt32LE(v >>> 0); return b; };
const f32 = (v) => { const b = Buffer.alloc(4); b.writeFloatLE(v); return b; };
const nstr = (s) => Buffer.concat([Buffer.from(s, 'utf8'), Buffer.from([0])]);

function header(format, flags, width, height, imageWidth = width, imageHeight = height) {
  return Buffer.concat([nstr('TEXV0005'), nstr('TEXI0001'), i32(format), i32(flags), i32(width), i32(height), i32(imageWidth), i32(imageHeight), u32(0)]);
}
function rgba4096() {
  const w = 4096, h = 4096, b = Buffer.allocUnsafe(w * h * 4);
  let o = 0;
  for (let y = 0; y < h; y++) for (let x = 0; x < w; x++) {
    b[o++] = (x * 31 + y * 17) & 255; b[o++] = (x * 7 + y * 43 + 11) & 255; b[o++] = (x * 13 + y * 29 + 23) & 255; b[o++] = ((x + y) % 5 === 0) ? 128 : 255;
  }
  return b;
}
function rawTex4kRgba() {
  const px = rgba4096();
  return Buffer.concat([header(0, 0, 4096, 4096), nstr('TEXB0001'), i32(1), i32(1), i32(4096), i32(4096), i32(px.length), px]);
}
function dxt4k() {
  // TexFormat.DXT5 = 3 (RGBA=0,DXT1=1? read enum: DXT1=6? We derive from source below)
  return null;
}
// Read enum numeric values from source to avoid hard-coding drift.
function enumValue(relPath, name) {
  const text = fs.readFileSync(path.join(repo, relPath), 'utf8');
  const m = text.match(new RegExp('\\b' + name + '\\s*=\\s*(-?\\d+)'));
  if (!m) throw new Error('enum value not found: ' + name);
  return Number(m[1]);
}
const TexFormat = {
  RGBA8888: enumValue('src/RePKG.Core/Texture/Enums/TexFormat.cs', 'RGBA8888'),
  DXT5: enumValue('src/RePKG.Core/Texture/Enums/TexFormat.cs', 'DXT5')
};
const TexFlags = { IsGif: enumValue('src/RePKG.Core/Texture/Enums/TexFlags.cs', 'IsGif'), IsVideoTexture: enumValue('src/RePKG.Core/Texture/Enums/TexFlags.cs', 'IsVideoTexture') };
const FreeImageUnknown = enumValue('src/RePKG.Core/Texture/Enums/FreeImageFormat.cs', 'FIF_UNKNOWN');

function dxt5Tex4096() {
  const w = 4096, h = 4096, blocks = (w / 4) * (h / 4), len = blocks * 16;
  const data = Buffer.allocUnsafe(len); let s = 0x51A7;
  for (let i = 0; i < len; i++) { s ^= s << 13; s ^= s >>> 17; s ^= s << 5; data[i] = s & 255; }
  return Buffer.concat([header(TexFormat.DXT5, 0, w, h), nstr('TEXB0001'), i32(1), i32(1), i32(w), i32(h), i32(len), data]);
}
function gifTex1024x16() {
  const w = 1024, h = 1024, px = Buffer.allocUnsafe(w * h * 4); let o = 0;
  for (let y = 0; y < h; y++) for (let x = 0; x < w; x++) {
    const c = ((x >> 6) + (y >> 6)) & 7;
    px[o++] = (x * 3 + c * 23) & 255; px[o++] = (y * 5 + c * 17) & 255; px[o++] = (c * 41 + ((x ^ y) & 31)) & 255; px[o++] = 255;
  }
  const parts = [header(TexFormat.RGBA8888, TexFlags.IsGif, w, h), nstr('TEXB0001'), i32(1), i32(1), i32(w), i32(h), i32(px.length), px];
  parts.push(nstr('TEXS0003'), i32(16), i32(w), i32(h));
  for (let i = 0; i < 16; i++) parts.push(i32(0), f32(0.05 + i * 0.005), f32(0), f32(0), f32(w), f32(h), f32(0), f32(0));
  return Buffer.concat(parts);
}
function videoTex() {
  const w = 1920, h = 1080, payload = Buffer.alloc(1024 * 1024);
  payload.writeUInt32BE(payload.length, 0); payload.write('ftypisom', 4, 'ascii');
  for (let i = 12; i < payload.length; i++) payload[i] = (i * 131 + 7) & 255;
  return Buffer.concat([header(TexFormat.RGBA8888, TexFlags.IsVideoTexture, w, h), nstr('TEXB0004'), i32(1), i32(FreeImageUnknown), i32(1), i32(1),
    i32(1), i32(2), nstr(''), i32(1), i32(w), i32(h), i32(0), i32(payload.length), i32(payload.length), payload]);
}
function writePkg(name, texBytes) {
  const entry = 'materials/' + name + '.tex';
  const entryName = Buffer.from(entry, 'utf8');
  const magic = Buffer.from('PKGV0001', 'utf8');
  const pkgPath = path.join(corpus, name + '.pkg');
  const head = Buffer.concat([i32(magic.length), magic, i32(1), i32(entryName.length), entryName, u32(0), u32(texBytes.length)]);
  fs.writeFileSync(pkgPath, Buffer.concat([head, texBytes]));
  return pkgPath;
}

const samples = [
  { name: 'rgba4096', pkg: writePkg('rgba4096', rawTex4kRgba()) },
  { name: 'dxt5_4096', pkg: writePkg('dxt5_4096', dxt5Tex4096()) },
  { name: 'gif1024x16', pkg: writePkg('gif1024x16', gifTex1024x16()) },
  { name: 'video_tex', pkg: writePkg('video_tex', videoTex()) }
];

const cli = path.join(repo, 'src', 'RePKG.Cli', 'bin', 'Release', 'net10.0', 'repkg.exe');
if (!fs.existsSync(cli)) throw new Error('Release CLI not built: ' + cli);
const psQuote = (s) => "'" + s.replaceAll("'", "''") + "'";
const results = [];
for (const sample of samples) {
  const out = path.join(outputs, sample.name);
  const log = path.join(logs, sample.name + '.log');
  const cmd = "$ErrorActionPreference='Stop'; $p = Start-Process -FilePath " + psQuote(cli) + " -ArgumentList @('extract'," + psQuote(sample.pkg) + ",'-o'," + psQuote(out) + ",'--stats','--lang','en') -PassThru -NoNewWindow -RedirectStandardOutput " + psQuote(log) + "; $peak=0; while(-not $p.HasExited){ try{ $p.Refresh(); $v=$p.PeakWorkingSet64; if($v -gt $peak){$peak=$v} }catch{}; Start-Sleep -Milliseconds 40 }; $p.WaitForExit(); Write-Output ('PEAK=' + $peak)";
  const ps = spawnSync('powershell.exe', ['-NoProfile', '-Command', cmd], { cwd: repo, encoding: 'utf8', windowsHide: true, timeout: 600000, maxBuffer: 16 * 1024 * 1024 });
  if (ps.status !== 0) throw new Error('benchmark run failed for ' + sample.name + ': ' + (ps.stderr || '').slice(-500));
  const peakMatch = String(ps.stdout).match(/PEAK=(\d+)/);
  const logText = fs.existsSync(log) ? fs.readFileSync(log, 'utf8') : '';
  const stages = {};
  for (const line of logText.split(/\r?\n/)) {
    const m = line.match(/^\s{2}(\S+)\s+([0-9.]+) ms\s+(\d+)\s*$/);
    if (m) stages[m[1]] = { ms: Number(m[2]), count: Number(m[3]) };
  }
  results.push({ sample: sample.name, peakWorkingSetMiB: peakMatch ? Number((Number(peakMatch[1]) / 1048576).toFixed(1)) : null, stages });
}
const baseline = { capturedAtUtc: new Date().toISOString(), machine: { cpus: os.cpus().length, cpu: os.cpus()[0]?.model, totalMemoryGiB: Number((os.totalmem() / 1073741824).toFixed(1)), node: process.version }, results };
fs.writeFileSync(path.join(repo, 'artifacts', 'bench-baseline.json'), JSON.stringify(baseline, null, 2));
console.log(JSON.stringify(baseline, null, 2));
