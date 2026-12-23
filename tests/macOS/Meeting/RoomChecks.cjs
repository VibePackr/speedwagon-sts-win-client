'use strict';

// Exercise the same press/release controller served to browsers without
// requesting a real device or permission from the developer's workstation.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const source = file => fs.readFileSync(path.join(__dirname,'../../../src/SpeedwagonSts.Mac',file),'utf8');

function page({secure = true, sampleRate = 48000} = {}) {
  const events = {}, packets = [], tracks = [], contexts = [], timers = new Map();
  const state = {allowed:true, busy:false, feedback:'', grants:0};
  function listen(key, handler) { events[key] = handler }
  const button = {classList:{add(){}, remove(){}}, setPointerCapture(){}, focus(){}};
  const document = {addEventListener:listen, hidden:false, body:{}, activeElement:null};
  class AudioContext {
    constructor() {
      this.audioWorklet = {async addModule(file) { assert.equal(file,'/Microphone.js') }};
      this.sampleRate = sampleRate;
      this.state = 'running';
      contexts.push(this);
    }
    async resume() {}
    async close() { this.state = 'closed' }
    createMediaStreamSource() { return {connect(){}, disconnect(){}} }
  }
  class AudioWorkletNode {
    constructor(_, name) {
      assert.equal(name,'turn-recorder');
      this.port = {close(){}};
    }
    connect(){}
    disconnect(){}
  }
  const navigator = {mediaDevices:{async getUserMedia({audio,video}) {
    state.grants++;
    assert.equal(video,false);
    assert.equal(audio.channelCount,1);
    if (state.deny) throw Error('Permission denied');
    if (state.pending) await state.pending;
    const track = {done:false, stop() { this.done = true }};
    tracks.push(track);
    return {getTracks:() => [track]};
  }}};
  const sandbox = {
    window:{isSecureContext:secure,AudioContext,AudioWorkletNode,addEventListener:listen},
    AudioContext, AudioWorkletNode, document, navigator, t:(_,en) => en,
    btoa:s => Buffer.from(s,'latin1').toString('base64'),
    setTimeout(fn,ms) { timers.set(ms,fn); return ms }, clearTimeout(ms) { timers.delete(ms) },
    setInterval() { return -1 }, clearInterval(){}
  };
  const {TurnInput,pcm16} = vm.runInNewContext(source('Talk.js')+'\n;({TurnInput,pcm16})',sandbox);
  const input = new TurnInput(button,{
    allowed:() => state.allowed, busy:() => state.busy, spoken:() => true,
    send:packet => packets.push(packet), feedback:value => state.feedback = value, update(){}, silence(){}
  });
  input.update();
  const pointer = {pointerId:9, button:0, isPrimary:true, preventDefault(){}};
  const down = () => button.onpointerdown(pointer);
  const up = () => button.onpointerup(pointer);
  function record(seconds) {
    assert.ok(input.active?.recording);
    input.active.node.port.onmessage({data:new Float32Array(sampleRate*seconds).fill(-0.5)});
  }
  function stopped() {
    assert.equal(input.active,null);
    assert.ok(tracks.every(t => t.done));
    assert.ok(contexts.every(t => t.state === 'closed'));
    assert.equal(timers.size,0);
  }
  return {input,pcm16,button,document,events,state,packets,timers,pointer,down,up,record,stopped};
}

async function checkTurns() {
  const blocked = page({secure:false});
  await blocked.input.authorize();
  assert.equal(blocked.state.grants,0);
  assert.equal(blocked.button.disabled,true);
  const denied = page();
  denied.state.deny = true;
  await denied.input.authorize();
  assert.equal(denied.input.armed,false);
  assert.match(denied.state.feedback,/type/);

  const p = page();
  assert.equal(p.state.grants,0);
  await p.input.authorize();
  assert.equal(p.input.armed,true);
  p.stopped();
  p.state.busy = true;
  p.down();
  assert.equal(p.packets.length,0);
  p.state.busy = false;
  p.down(); p.up();
  await p.input.speaking(true);
  assert.equal(p.state.grants,1);
  assert.ok(p.packets.every(x => x.type !== 'voice'));
  p.stopped();

  // If permission resolves after release, stop the late track immediately.
  let approve;
  p.state.pending = new Promise(done => { approve = done });
  p.down();
  const opening = p.input.speaking(true);
  await new Promise(done => setImmediate(done));
  assert.equal(p.state.grants,2);
  p.up();
  approve();
  await opening;
  p.stopped();
  p.down();
  p.timers.get(4200)();
  p.stopped();
  p.down();
  await p.input.speaking(true);
  p.record(0.15); p.up();
  p.stopped();
  for (const cancel of [
    () => p.button.onpointercancel(p.pointer),
    () => p.button.onlostpointercapture(p.pointer),
    () => p.events.blur(),
    () => p.events.keydown({code:'Escape',preventDefault(){}}),
    () => { p.document.hidden = true; p.events.visibilitychange(); p.document.hidden = false },
    () => p.input.speaking(false),
    () => { p.state.allowed = false; p.up(); p.state.allowed = true },
    () => p.events.pagehide()
  ]) {
    p.down();
    await p.input.speaking(true);
    p.record(0.7);
    cancel(); p.up();
    p.stopped();
    assert.ok(p.packets.every(x => x.type !== 'voice'));
  }
  assert.equal(p.input.armed,false);
  for (const sampleRate of [44100,48000]) {
    const q = page({sampleRate});
    await q.input.authorize();
    const key = {code:'Space',preventDefault(){}};
    q.button.onkeydown(key);
    q.button.onkeydown({...key,repeat:true});
    assert.equal(q.packets.filter(x => x.type === 'request').length,1);
    await q.input.speaking(true);
    q.record(0.5);
    q.button.onkeyup(key);
    q.stopped();
    const data = Buffer.from(q.packets.at(-1).audio,'base64');
    assert.equal(data.length,16000);
    assert.equal(data.readInt16LE(0),-16384);
    q.down(); await q.input.speaking(true);
    q.record(12.1); q.up();
    q.stopped();
    assert.equal(q.packets.filter(x => x.type === 'voice').length,2);
    assert.equal(Buffer.from(q.packets.at(-1).audio,'base64').length,384000);
    q.down(); await q.input.speaking(true);
    q.record(1);
    q.timers.get(12000)();
    q.up();
    q.stopped();
    assert.equal(q.packets.filter(x => x.type === 'voice').length,3);
  }
  console.log('PASS · microphone permission, late grants, key and pointer turns, cancellation, 12 s limit and mono PCM');
}

checkTurns().catch(error => { console.error(error); process.exitCode = 1 });
