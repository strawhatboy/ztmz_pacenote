// Exercise the offline player in Node without shipping browser dependencies.
const assert = require('node:assert/strict')
const { execFileSync } = require('node:child_process')
const fs = require('node:fs')
const path = require('node:path')
const vm = require('node:vm')

const args = process.argv.slice(2)
const root = path.resolve(args.find(arg => !arg.startsWith('--')) || path.join(__dirname, 'export'))
const html = fs.readFileSync(path.join(root, 'watch.html'), 'utf8')
const source = html.match(/<script>([\s\S]+?)<\/script>/)[1]

function element() {
  return {
    children: [],
    append(...nodes) { this.children.push(...nodes) },
    replaceChildren() { this.children = [] },
    setAttribute(name, value) { this[name] = String(value) }
  }
}
const ui = Object.fromEntries(Array.from(html.matchAll(/ id="(\w+)"/g), m => [m[1], element()]))
const video = Object.assign(ui.v, {
  paused: true, currentTime: 0,
  async play() { this.paused = false }
})
const location = new URL('file:///watch.html#preview')
const events = {}
const sandbox = {
  location, navigator: { language: 'zh-CN' },
  window: { addEventListener(event, handler) { events[event] = handler } },
  document: {
    documentElement: {}, getElementById: id => ui[id],
    createElement: element, createTextNode: text => text
  }
}
vm.runInNewContext(source, sandbox)
assert.equal(video.src, 'ZTMZ-Preview-Audio-zh.mp4')
assert.equal(ui.videos.children.length, 4)
const episodes = vm.runInNewContext('episodes', sandbox)
const expected = { start: 93.6, voices: 24, double: 29.6, preview: 21 }

function seconds(stamp) {
  const [h, m, s] = stamp.replace(',', '.').split(':').map(Number)
  return h * 3600 + m * 60 + s
}

function verifyCaptions(file, duration) {
  const cues = fs.readFileSync(file, 'utf8').trim().split(/\r?\n\r?\n/)
  let previous = 0
  for (const [i, cue] of cues.entries()) {
    const [number, span, ...lines] = cue.split(/\r?\n/)
    const [start, end] = span.split(' --> ').map(seconds)
    assert.equal(Number(number), i + 1)
    assert.ok(start >= previous && end > start && end <= duration, file + ' ' + span)
    assert.ok(lines.join('').trim())
    previous = end
  }
  return cues.length
}

function verifyMedia(base, duration) {
  const probe = path.resolve(__dirname, '../ffmpeg-verify/ffmpeg/bin/ffprobe.exe')
  const binary = fs.existsSync(probe) ? probe : 'ffprobe'
  const { streams } = JSON.parse(execFileSync(binary, [
    '-v', 'error', '-show_streams', '-of', 'json', base + '.mp4'
  ]))
  const v = streams.find(s => s.codec_type === 'video')
  const a = streams.find(s => s.codec_type === 'audio')
  assert.equal(v.codec_name, 'h264')
  assert.equal(v.width, 1920)
  assert.equal(v.height, 1080)
  assert.equal(v.avg_frame_rate, '60/1')
  assert.equal(Number(v.nb_frames), Math.round(duration * 60))
  assert.equal(a.codec_name, 'aac')
  assert.equal(a.channels, 2)
  assert.equal(a.sample_rate, '48000')
  assert.ok(Math.abs(Number(a.duration) - duration) < 0.05)
  assert.ok(fs.statSync(base + '.jpg').size > 0)
}

for (const [i, episode] of episodes.entries()) {
  const duration = expected[episode.id]
  ui.videos.children[i].onclick()
  assert.equal(location.hash, '#' + episode.id)
  events.hashchange()
  video.duration = duration
  video.currentTime = 0
  video.onloadedmetadata()
  assert.equal(ui.videos.children[i]['aria-pressed'], 'true')
  assert.equal(episode.chapters[0][0], 0)
  for (const code of ['zh', 'en']) {
    const before = video.currentTime
    ui[code].onclick()
    video.currentTime = 0
    video.onloadedmetadata()
    const base = episode.file + code
    assert.equal(video.currentTime, before)
    assert.equal(video.src, base + '.mp4')
    assert.equal(ui.videoFile.href, video.src)
    assert.equal(ui.srt.href, base + '.srt')
    assert.equal(video.poster, base + '.jpg')
    assert.equal(ui.heading.textContent, episode.title[code === 'zh' ? 0 : 1])
    assert.equal(ui.marks.children.length, episode.chapters.length)
    for (const [index, button] of ui.marks.children.entries()) {
      button.onclick()
      video.ontimeupdate()
      assert.equal(video.currentTime, episode.chapters[index][0])
      assert.ok(video.currentTime < duration)
      assert.equal(button['aria-pressed'], 'true')
      assert.equal(ui.marks.children.filter(el => el['aria-pressed'] === 'true').length, 1)
    }
    const file = path.join(root, base)
    const count = verifyCaptions(file + '.srt', duration)
    if (args.includes('--media')) verifyMedia(file, duration)
    console.log(base, count, 'captions,', episode.chapters.length, 'chapters')
  }
}
location.hash = '#unknown'
events.hashchange()
assert.equal(video.src, 'ZTMZ-First-Corner-en.mp4')
