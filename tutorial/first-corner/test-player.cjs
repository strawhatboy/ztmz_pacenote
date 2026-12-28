// Exercise the local HTML with no browser or npm dependencies.
// node test-player.cjs [export-directory] [--media | --navigation-only]
const assert = require('node:assert/strict')
const { execFileSync } = require('node:child_process')
const fs = require('node:fs')
const path = require('node:path')
const vm = require('node:vm')

const args = process.argv.slice(2)
const root = path.resolve(args.find(arg => !arg.startsWith('--')) || path.join(__dirname, 'export'))
const html = fs.readFileSync(path.join(root, 'watch.html'), 'utf8')
const source = html.match(/<script>([\s\S]+?)<\/script>/)[1]
const duration = 533.45
const chapters = [
  ['start', 0, '00:00', '安装与试听', 'Install and test the voice'],
  ['voices', 54.75, '00:54.75', '下载和切换领航员', 'Download and switch co-drivers'],
  ['preview', 79.4, '01:19.4', '试听没声音？', 'Can’t hear the preview?'],
  ['double', 104.05, '01:44.05', '启动游戏，解决重复报读', 'Start DR2 and fix double calls'],
  ['stage', 164.95, '02:44.95', '试听正常，进游戏却没路书？', 'Preview works, but no calls in game?'],
  ['timing', 193.2, '03:13.2', '路书报得太早或太晚？', 'Calls too early or too late?'],
  ['mix', 217.7, '03:37.7', '播放音量与语速', 'Volume and speech rate'],
  ['effects', 244.05, '04:04.05', '语音间隔与对讲机特效', 'Pauses and radio effect'],
  ['hud', 268.8, '04:28.8', '游戏内仪表盘', 'In-game dashboards'],
  ['editor', 294.85, '04:54.85', '查看与编辑路书', 'Edit a pacenote'],
  ['profile', 365.8, '06:05.8', '创建与切换路书配置', 'Create and switch profiles'],
  ['obs', 400.8, '06:40.8', '用 OBS 录制回放画面', 'Replay with OBS video'],
  ['studio', 469.75, '07:49.75', '创作自己的语音包', 'Create a voice pack']
]
const titleColumn = code => code === 'zh' ? 3 : 4
const fileName = code => 'ZTMZ-WPF-Guide-' + code
assert.equal((html.match(/<video\b/g) || []).length, 1)
assert.doesNotMatch(html, /<script[^>]+src=|<link[^>]+stylesheet|@import|https?:\/\/[^"'\s]+\.mp4/)
assert.match(html, /href="https:\/\/gitee\.com\/ztmz\/ztmz_pacenote\/releases"/)
assert.match(html, /<video[^>]+controls[^>]+playsinline/)

function element(tag) {
  return {
    tag, children: [], style: { setProperty(k, v) { this[k] = String(v) } },
    append(...items) { this.children.push(...items) },
    setAttribute(k, value) { this[k] = String(value) },
    removeAttribute(k) { delete this[k] }
  }
}

// Setting a source discards the element's old position until loadedmetadata.
// Keep a real hash history so Back, Forward and repeated jumps are meaningful.
function player(locale, fragment = '') {
  const ui = Object.fromEntries(Array.from(html.matchAll(/<(\w+)[^>]*\sid="(\w+)"/g), m => [m[2], element(m[1])]))
  const v = Object.assign(ui.v, {
    paused: true, ended: false, currentTime: 0, playbackRate: 1, loads: 0,
    play() { this.paused = false; this.ended = false; return Promise.resolve() },
    metadata() { this.duration = duration; this.onloadedmetadata() }
  })
  Object.defineProperty(v, 'src', {
    get() { return this.file },
    set(value) {
      this.loads++
      this.file = value
      this.currentTime = 0
      this.duration = NaN
      this.paused = true
      this.ended = false
      this.playbackRate = 1
    }
  })
  const events = {}
  const history = [fragment]
  let cursor = 0
  const location = {
    get hash() { return history[cursor] },
    set hash(value) {
      const hash = value ? '#' + value.replace(/^#/, '') : ''
      if (this.hash !== hash) history.splice(++cursor, history.length, hash)
    }
  }
  function move(by) {
    cursor += by
    assert.ok(cursor >= 0 && cursor < history.length)
    events.hashchange()
  }
  const document = {
    documentElement: {}, getElementById: id => ui[id], createElement: element
  }
  vm.runInNewContext(source, {
    location, document, navigator: { language: locale },
    window: { addEventListener(event, handler) { events[event] = handler } }
  }, { filename: 'watch.html', timeout: 1000 })
  const links = ui.chapters.children
  function jump(i) {
    const old = location.hash
    let prevented = false
    links[i].onclick({ button: 0, preventDefault() { prevented = true } })
    assert.ok(prevented)
    assert.equal(location.hash, '#' + chapters[i][0])
    if (old !== location.hash) events.hashchange()
  }
  function active(i) {
    assert.equal(links.filter(a => a['aria-current']).length, 1)
    assert.equal(links[i]['aria-current'], 'location')
    assert.equal(ui.number.textContent, String(i + 1).padStart(2, '0'))
    assert.equal(ui.heading.textContent, links[i].children[1].textContent)
    assert.ok(ui.detail.textContent)
    const progress = Number(links[i].style['--played'])
    assert.ok(progress >= 0 && progress <= 1)
  }
  function language(code) {
    const base = fileName(code)
    assert.equal(v.src, base + '.mp4')
    assert.equal(v.lang, code === 'zh' ? 'zh-CN' : 'en')
    assert.equal(v.poster, base + '.jpg')
    assert.equal(ui.srt.href, base + '.srt')
    assert.equal(ui.videoFile.href, base + '.mp4')
    assert.match(ui.installer.textContent, code === 'zh' ? /最新版/ : /latest release/i)
    if (ui.number.textContent === '01') {
      assert.match(ui.detail.textContent, code === 'zh' ? /绿色「最新版」/ : /green Latest badge/)
      assert.ok(ui.detail.textContent.includes('.exe'))
    }
    assert.equal(ui.total.textContent, '08:53.45')
    assert.equal(document.documentElement.lang, code === 'zh' ? 'zh-CN' : 'en')
    assert.equal(ui.title.textContent, code === 'zh' ? 'ZTMZ 路书工具入门' : 'ZTMZ Pacenote Tool Guide')
    assert.equal(ui[code]['aria-pressed'], 'true')
    assert.equal(ui[code === 'en' ? 'zh' : 'en']['aria-pressed'], 'false')
    assert.equal(links.length, chapters.length)
    for (const [i, item] of chapters.entries()) {
      const el = links[i]
      assert.equal(el.tag, 'a')
      assert.ok(el['aria-label'].includes(item[titleColumn(code)]) && el['aria-label'].includes(item[2]))
      assert.equal(el.href, '#' + item[0])
      assert.deepEqual(el.children.map(span => span.textContent),
        [String(i + 1).padStart(2, '0'), item[titleColumn(code)], item[2]])
    }
  }
  return { ui, v, location, links, history, jump, move, active, language }
}

for (const locale of ['zh-CN', 'en-US']) {
  const code = locale.slice(0, 2)
  for (const [i, chapter] of chapters.entries()) {
    const deep = player(locale, '#' + chapter[0])
    deep.language(code)
    deep.v.metadata()
    assert.equal(deep.v.currentTime, chapter[1])
    assert.equal(deep.v.paused, true)
    deep.active(i)
  }
  const { ui, v, location, history, jump, move, active, links, language } = player(locale, '#unknown')
  v.metadata()
  language(code)
  active(0)
  const other = code === 'zh' ? 'en' : 'zh'
  for (const [i, chapter] of chapters.entries()) {
    jump(i)
    assert.equal(v.currentTime, chapter[1])
    assert.equal(v.paused, false)
    active(i)
    if (i) {
      v.currentTime = chapter[1] - 1 / 60
      v.onseeking()
      active(i - 1)
      v.currentTime = chapter[1]
      v.ontimeupdate()
      active(i)
    }
  }
  assert.equal(v.loads, 1)
  assert.equal(history.length, 1 + chapters.length)
  v.currentTime = duration - 4
  v.ontimeupdate()
  jump(chapters.length - 1)
  assert.equal(v.currentTime, chapters.at(-1)[1])
  assert.equal(history.length, 1 + chapters.length)
  move(-1)
  active(chapters.length - 2)
  assert.equal(v.currentTime, chapters.at(-2)[1])
  move(1)
  active(chapters.length - 1)
  assert.equal(v.loads, 1)
  assert.equal(v.currentTime, chapters.at(-1)[1])
  links[2].onclick({ ctrlKey: true, preventDefault() { assert.fail('Ctrl-click should remain native') } })
  assert.equal(location.hash, '#studio')
  const previewPosition = chapters[2][1] + 10.125
  v.currentTime = previewPosition
  v.playbackRate = 1.25
  v.onseeked()
  active(2)
  ui[other].onclick()
  v.ontimeupdate()
  v.metadata()
  language(other)
  active(2)
  assert.equal(v.loads, 2)
  assert.equal(v.currentTime, previewPosition)
  assert.equal(v.playbackRate, 1.25)
  assert.equal(v.paused, false)
  ui[other].onclick()
  assert.equal(v.loads, 2)
  v.paused = true
  // A second toggle before metadata must retain the original time and pause state.
  ui[code].onclick()
  const staleMetadata = v.onloadedmetadata
  ui[other].onclick()
  staleMetadata()
  v.metadata()
  language(other)
  active(2)
  assert.equal(v.paused, true)
  assert.equal(v.currentTime, previewPosition)
  assert.equal(v.playbackRate, 1.25)
  v.currentTime = duration
  v.ended = true
  v.onended()
  active(chapters.length - 1)
  assert.equal(ui.elapsed.textContent, ui.total.textContent)
  assert.equal(links.at(-1).style['--played'], '1')
  assert.equal(history.length, 1 + chapters.length)
}
{
  const { ui, v, jump, active, move, language } = player('zh-TW')
  jump(chapters.length - 1)
  ui.en.onclick()
  jump(2)
  v.metadata()
  language('en')
  assert.equal(v.currentTime, chapters[2][1])
  assert.equal(v.paused, false)
  active(2)
  move(-1)
  active(chapters.length - 1)
  move(-1)
  active(0)
  v.onerror()
  assert.equal(ui.error.hidden, false)
  assert.ok(ui.error.textContent.includes(fileName('en') + '.mp4'))
  ui.zh.onclick()
  assert.equal(ui.error.hidden, true)
}
console.log('Player OK · thirteen deep links, precise seeking, Back/Forward, global position and language switching')

function seconds(stamp) {
  assert.match(stamp, /^\d\d:\d\d:\d\d,\d{3}$/)
  const [h, m, s] = stamp.replace(',', '.').split(':').map(Number)
  assert.ok(m < 60 && s < 60)
  return h * 3600 + m * 60 + s
}
function verifyCaptions(file, code) {
  const cues = fs.readFileSync(file, 'utf8').trim().split(/\r?\n\r?\n/)
  const coverage = chapters.map(() => 0)
  const text = chapters.map(() => [])
  let previous = 0
  for (const [i, cue] of cues.entries()) {
    const [number, span, ...lines] = cue.split(/\r?\n/)
    const [start, end] = span.split(' --> ').map(seconds)
    assert.equal(Number(number), i + 1)
    assert.ok(start >= previous && end > start && end <= duration, file + ' ' + span)
    assert.ok(lines.join('').trim())
    let chapter = 0
    while (chapter + 1 < chapters.length && start >= chapters[chapter + 1][1]) chapter++
    assert.ok(start >= chapters[chapter][1] && end <= (chapters[chapter + 1]?.[1] ?? duration), span)
    if (!coverage[chapter]) {
      const delay = start - chapters[chapter][1]
      assert.ok(delay < 1, chapters[chapter][0] + ' missing spoken introduction')
    }
    coverage[chapter]++
    text[chapter].push(...lines)
    previous = end
  }
  const opening = text[0]
  const words = id => text[chapters.findIndex(ch => ch[0] === id)].join(' ')
  assert.match(words('stage'), code === 'zh'
    ? /权限提示.*查看解决方法.*以管理员身份重启 ZTMZ.*「是」/
    : /warning.*Show options.*Restart ZTMZ as administrator.*Yes/i)
  assert.doesNotMatch(words('stage'), /退出游戏|关闭游戏|退出 Steam|(?:close|quit|exit) (?:the game|Steam)/i)
  assert.match(words('editor'), code === 'zh' ? /240.*250.*搜索.*右二.*拖.*蓝色竖线.*删除.*叉号/ : /240.*250.*search.*2_right.*drag.*blue line.*delete.*cross/i)
  assert.match(words('studio'), code === 'zh' ? /新建语音包.*左三.*添加音频.*试听.*仅显示缺失.*导出.*赛道上见/ : /voice pack.*3_left.*audio.*preview.*missing.*export.*see you/i)
  // Explain the point of the walkthrough before giving download instructions.
  assert.match(opening.join(' '), code === 'zh'
    ? /草帽.*领航员.*改.*路书.*最新(版|发行版)/
    : /Caomao.*co-driver.*edit.*latest release/i)
  assert.doesNotMatch(opening.join(' '), /\b[vV]?\d+\.\d+\.\d+|installer shown here|画面上这个安装包/)
  assert.ok(coverage.every(n => n > 0), file + ' must cover every chapter')
  return cues.length
}
function verifyMedia(base, code) {
  const probe = path.resolve(__dirname, '../ffmpeg-verify/ffmpeg/bin/ffprobe.exe')
  const binary = fs.existsSync(probe) ? probe : 'ffprobe'
  const result = JSON.parse(execFileSync(binary, [
    '-v', 'error', '-show_streams', '-show_chapters', '-of', 'json', base + '.mp4'
  ]))
  const video = result.streams.filter(s => s.codec_type === 'video' && !s.disposition?.attached_pic)
  const audio = result.streams.filter(s => s.codec_type === 'audio')
  assert.equal(video.length, 1)
  assert.equal(audio.length, 1)
  const [v] = video
  const [a] = audio
  assert.equal(v.codec_name, 'h264')
  assert.equal(v.width, 1920)
  assert.equal(v.height, 1080)
  assert.equal(v.avg_frame_rate, '60/1')
  assert.equal(Number(v.nb_frames), Math.round(duration * 60))
  assert.equal(Number(v.duration), duration)
  assert.equal(a.codec_name, 'aac')
  assert.equal(a.channels, 2)
  assert.equal(a.sample_rate, '48000')
  assert.ok(Math.abs(Number(a.duration) - duration) < 0.05)
  assert.equal(result.chapters.length, chapters.length)
  for (const [i, ch] of result.chapters.entries()) {
    assert.equal(Number(ch.start_time), chapters[i][1])
    assert.equal(Number(ch.end_time), chapters[i + 1]?.[1] ?? duration)
    assert.equal(ch.tags.title, chapters[i][titleColumn(code)])
  }
  const poster = fs.readFileSync(base + '.jpg')
  assert.equal(poster.readUInt16BE(0), 0xffd8)
  assert.equal(poster.readUInt16BE(poster.length - 2), 0xffd9)
}
if (!args.includes('--navigation-only') || args.includes('--media')) {
  for (const code of ['zh', 'en']) {
    const base = path.join(root, fileName(code))
    const labels = fs.readFileSync(path.join(root, 'chapters-guide-' + code + '.txt'), 'utf8')
    assert.deepEqual(labels.trim().split(/\r?\n/), chapters.map(ch => ch[2] + '  ' + ch[titleColumn(code)]))
    const count = verifyCaptions(base + '.srt', code)
    if (args.includes('--media')) verifyMedia(base, code)
    console.log(fileName(code), count, 'captions,', chapters.length, 'chapters', args.includes('--media') ? '· media OK' : '')
  }
}
