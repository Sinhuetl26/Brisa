'use strict';
const http = require('node:http');
const { execFileSync } = require('node:child_process');
const path = require('node:path');

// Clip generado en memoria. No lee ni publica archivos locales.
const ffmpeg = path.join(process.env.LOCALAPPDATA, 'Brisa', 'tools', 'ffmpeg.exe');
const clip = execFileSync(ffmpeg, [
  '-hide_banner', '-loglevel', 'error', '-nostdin',
  '-f', 'lavfi', '-i', 'testsrc2=size=480x270:rate=24:duration=6',
  '-f', 'lavfi', '-i', 'sine=frequency=330:sample_rate=44100:duration=6',
  '-af', 'volume=0.2,afade=t=in:d=0.1,afade=t=out:st=5.8:d=0.2',
  '-c:v', 'libx264', '-threads', '2', '-preset', 'veryfast', '-crf', '23',
  '-pix_fmt', 'yuv420p', '-g', '24', '-c:a', 'aac', '-b:a', '96k',
  '-movflags', '+frag_keyframe+empty_moov+default_base_moof', '-f', 'mp4', 'pipe:1'
], { windowsHide: true, maxBuffer: 8 * 1024 * 1024 });
if (clip.toString('ascii', 4, 8) !== 'ftyp') throw Error('FFmpeg no genero el MP4.');

// El extractor generico de yt-dlp interpreta un canal RSS como una lista.
// Las 23 pistas permiten comprobar un lote de 20 y otro de 3.
const origin = 'http://127.0.0.1:43829';
const album = '/playlist/album.html';
const tracks = Array.from({ length: 23 }, (_, i) =>
  '/pista' + String(i + 1).padStart(2, '0') + '.mp4');
function makeFeed(n) { const suffix = n === 3 ? "?corta=1" : ""; return Buffer.from(`<?xml version="1.0" encoding="UTF-8"?>
<rss version="2.0"><channel>
  <title>Album de prueba de Brisa</title>
  <link>${origin}${album}</link>
  <description>Lista local de 23 pistas</description>
  ${tracks.slice(0, n).map((track, i) => `<item>
    <title>Pista ${i + 1}</title>
    <link>${origin}${track}${suffix}</link>
    <enclosure url="${origin}${track}${suffix}" type="video/mp4" length="${clip.length}"/>
  </item>`).join('\n')}
</channel></rss>`); }

const attempts = new Map();
http.createServer((req, res) => {
  let name = req.url.split('?')[0];
  if (name === '/counts') return res.end(JSON.stringify(Object.fromEntries(attempts)));
  if (['/Once.mp4','/Deny.mp4','/Busy.mp4','/Always.mp4','/Stop.mp4'].includes(name)) {
    const n = (attempts.get(name) || 0) + 1;
    attempts.set(name,n);
    if (name === '/Deny.mp4' || (name === '/Once.mp4' && n === 1)) return res.writeHead(403).end();
    if (name === '/Always.mp4' || name === '/Stop.mp4' || (name === '/Busy.mp4' && n < 3)) return res.writeHead(503).end();
    name = '/Prueba.mp4';
  }
  if (name !== album && name !== '/Prueba.mp4' && name !== '/Lenta.mp4' && !tracks.includes(name)) {
    return res.writeHead(404).end();
  }
  if (!['GET', 'HEAD'].includes(req.method)) return res.writeHead(405).end();
  if (name === album) {
    const feed = makeFeed(req.url.endsWith("?n=3") ? 3 : 23);
    res.writeHead(200, {
      'Content-Type': 'application/rss+xml; charset=utf-8',
      'Content-Length': feed.length
    });
    return res.end(req.method === 'HEAD' ? undefined : feed);
  }

  const { range } = req.headers;
  const headers = { 'Content-Type': 'video/mp4', 'Accept-Ranges': 'bytes' };
  let start = 0, end = clip.length - 1;
  if (range) {
    const match = /^bytes=([0-9]*)-([0-9]*)$/.exec(range);
    if (match) {
      start = match[1] ? Number(match[1]) : Math.max(0, clip.length - Number(match[2]));
      if (match[1] && match[2]) end = Math.min(end, Number(match[2]));
    }
    if (!match || start > end) {
      return res.writeHead(416, { 'Content-Range': 'bytes */' + clip.length }).end();
    }
    headers['Content-Range'] = 'bytes ' + start + '-' + end + '/' + clip.length;
  }
  headers['Content-Length'] = end - start + 1;
  res.writeHead(range ? 206 : 200, headers);
  if (req.method === 'HEAD') return res.end();
  if (name !== '/Lenta.mp4' && (name !== '/pista01.mp4' || req.url.endsWith('?corta=1'))) return res.end(clip.subarray(start, end + 1));

  // Reparte la descarga completa en unos 45 segundos.
  const step = Math.ceil(clip.length / 180);
  const slow = setInterval(() => {
    const next = Math.min(start + step, end + 1);
    res.write(clip.subarray(start, next));
    start = next;
    if (start > end) {
      clearInterval(slow);
      res.end();
    }
  }, 250);
  res.on('close', () => clearInterval(slow));
}).listen(43829, '127.0.0.1', () => {
  console.log(origin + '/Prueba.mp4 y /Lenta.mp4 (' + clip.length + ' bytes)');
  console.log(origin + album + ' (' + tracks.length + ' pistas)');
});
