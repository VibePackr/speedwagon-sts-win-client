'use strict';

function encodeBytes(bytes) {
  let value = '';
  for (let start = 0; start < bytes.length; start += 8192)
    value += String.fromCharCode(...bytes.subarray(start, start + 8192));
  return btoa(value);
}

// Average source samples between the new sample boundaries. Limit the encoded
// buffer to 12 seconds even if a browser throttles the watchdog in background.
function pcm16(blocks, count, sampleRate) {
  const samples = new Float32Array(count);
  let position = 0;
  for (const block of blocks) { samples.set(block, position); position += block.length }
  const step = sampleRate / 16000;
  const output = new Uint8Array(Math.min(192000, Math.floor(count / step)) * 2);
  const view = new DataView(output.buffer);
  for (let i = 0; i < output.length / 2; i++) {
    const start = Math.floor(i * step), end = Math.max(start + 1, Math.floor((i + 1) * step));
    let sum = 0;
    for (let j = start; j < end; j++) sum += samples[j];
    const value = Math.max(-1, Math.min(1, sum / (end - start)));
    view.setInt16(2 * i, Math.round(value * (value < 0 ? 32768 : 32767)), true);
  }
  return output;
}

class TurnInput {
  constructor(button, hooks) {
    this.button = button;
    this.hooks = hooks;
    this.armed = false;
    this.active = null;
    this.checking = false;
    this.epoch = 0;
    this.available = !!(window.isSecureContext && navigator.mediaDevices?.getUserMedia &&
      window.AudioContext && window.AudioWorkletNode);
    button.title = t('마이크 허용 후 버튼 또는 스페이스바를 길게 누르세요. Esc로 취소합니다.',
                     'Enable the microphone, then hold this button or Space. Escape cancels.');
    button.onclick = () => { if (!this.armed) this.authorize() };
    button.oncontextmenu = event => event.preventDefault();
    button.onpointerdown = e => {
      if (!this.armed || this.active || !e.isPrimary || e.button !== 0) return;
      e.preventDefault();
      button.setPointerCapture(e.pointerId);
      this.begin(e.pointerId);
    };
    button.onpointerup = e => { if (this.active?.pointer === e.pointerId) this.end(true) };
    button.onpointercancel = button.onlostpointercapture = e => {
      if (this.active?.pointer === e.pointerId) this.end(false);
    };
    button.onkeydown = e => {
      if (!this.armed || !['Space','Enter'].includes(e.code)) return;
      e.preventDefault();
      if (!e.repeat && !this.active) this.begin(e.code);
    };
    button.onkeyup = e => {
      if (this.active?.pointer === e.code) { e.preventDefault(); this.end(true) }
    };
    button.onblur = () => { if (typeof this.active?.pointer === 'string') this.end(false) };
    document.addEventListener('keydown', e => {
      if (e.code !== 'Escape' || !this.active) return;
      e.preventDefault();
      this.end(false);
      this.hooks.feedback(t('녹음을 취소했습니다.','Recording cancelled.'));
    });
    window.addEventListener('pagehide', () => this.reset());
    window.addEventListener('blur', () => this.end(false));
    document.addEventListener('visibilitychange', () => { if (document.hidden) this.end(false) });
  }

  microphone() {
    return navigator.mediaDevices.getUserMedia({
      audio: {channelCount:1, echoCancellation:true, noiseSuppression:true}, video:false
    });
  }

  async authorize() {
    if (this.checking || !this.available || !this.hooks.allowed()) return;
    const epoch = this.epoch;
    this.checking = true;
    this.update();
    try {
      const stream = await this.microphone();
      for (const track of stream.getTracks()) track.stop();
      if (epoch !== this.epoch || !this.hooks.allowed()) return;
      this.armed = true;
      this.hooks.feedback(t('버튼 또는 스페이스바를 누른 채 녹음 표시가 뜨면 말씀하세요. Esc로 취소합니다.',
                            'Hold the button or Space. Speak when recording starts. Escape cancels.'));
    } catch {
      if (epoch === this.epoch) this.hooks.feedback(t('마이크를 열 수 없어요. 글로 답할 수 있습니다.','Microphone unavailable. You can still type.'));
    } finally {
      this.checking = false;
      this.update();
      if (this.armed && epoch === this.epoch && document.activeElement === document.body)
        this.button.focus({preventScroll:true});
    }
  }

  reset() {
    this.epoch++;
    this.end(false);
    this.armed = false;
    this.update();
  }

  update() {
    if (this.active) return;
    const busy = this.hooks.busy();
    this.button.disabled = !this.available || !this.hooks.allowed() || busy || this.checking;
    this.button.classList.remove('live');
    this.button.textContent = !this.available ? t('음성은 HTTPS와 지원 브라우저 필요','Voice requires HTTPS and a compatible browser')
      : !this.hooks.spoken() ? t('이 언어는 글로 답할 수 있어요','Text only for this language')
      : busy ? t('다른 참가자가 발언 중','Another participant is speaking')
      : this.checking ? t('권한 확인 중…','Checking permission…')
      : this.armed ? t('누르고 말하기 · 최대 12초','Hold to talk · 12 s max')
      : t('마이크 허용','Enable microphone');
  }

  begin(pointer) {
    if (!this.armed || !this.hooks.allowed() || this.hooks.busy() || this.active) return;
    this.hooks.silence();
    this.hooks.feedback('');
    const turn = this.active = {pointer, blocks:[], count:0, recording:false};
    try {
      turn.context = new AudioContext();
      turn.ready = Promise.all([turn.context.resume(), turn.context.audioWorklet.addModule('/Microphone.js')]);
      turn.ready.catch(() => { if (this.active === turn) this.fail() });
      this.button.textContent = t('발언 준비 중…','Getting ready…');
      turn.timer = setTimeout(() => { if (this.active === turn) this.fail() }, 4200);
      this.hooks.send({type:'request'});
      this.hooks.update();
    } catch { this.fail() }
  }

  async speaking(mine) {
    const turn = this.active;
    if (!mine) { this.end(false); this.update(); return }
    if (!turn) { this.hooks.send({type:'release'}); return }
    if (turn.opening) return;
    turn.opening = true;
    try {
      await turn.ready;
      if (this.active !== turn) return;
      const stream = await this.microphone();
      if (this.active !== turn) { for (const track of stream.getTracks()) track.stop(); return }
      turn.stream = stream;
      for (const track of stream.getTracks()) track.onended = () => { if (this.active === turn) this.end(false) };
      const context = turn.context;
      turn.source = context.createMediaStreamSource(stream);
      turn.node = new AudioWorkletNode(context, 'turn-recorder', {channelCount:1, channelCountMode:'explicit'});
      turn.node.port.onmessage = ({data}) => {
        if (this.active !== turn) return;
        turn.blocks.push(data);
        turn.count += data.length;
        if (turn.count >= 12 * context.sampleRate) this.end(true);
      };
      turn.source.connect(turn.node);
      turn.node.connect(context.destination);
      if (context.state !== 'running') { this.fail(); return }
      clearTimeout(turn.timer);
      turn.recording = true;
      this.button.classList.add('live');
      let seconds = 12;
      const counter = () => {
        this.button.textContent = t('● 녹음 중 · 놓으면 전송 ','● Recording · Release to send ') + seconds + 's';
      };
      counter();
      turn.interval = setInterval(() => { seconds--; if (seconds > 0) counter() }, 1000);
      turn.timer = setTimeout(() => { if (this.active === turn) this.end(true) }, 12000);
    } catch { if (this.active === turn) this.fail() }
  }

  fail() {
    this.end(false);
    this.hooks.feedback(t('마이크를 시작하지 못했습니다. 글로 답하거나 다시 시도하세요.','Could not start the microphone. Type or try again.'));
  }

  end(submit) {
    const turn = this.active;
    if (!turn) return;
    this.active = null;
    clearTimeout(turn.timer);
    clearInterval(turn.interval);
    for (const track of turn.stream?.getTracks() || []) track.stop();
    turn.source?.disconnect();
    turn.node?.disconnect();
    turn.node?.port.close();
    turn.context?.close().catch(() => {});
    const ready = turn.recording && turn.count >= turn.context.sampleRate / 4;
    if (submit && ready && this.hooks.allowed()) {
      this.hooks.send({type:'voice',audio:encodeBytes(pcm16(turn.blocks, turn.count, turn.context.sampleRate))});
    } else {
      this.hooks.send({type:'release'});
      if (submit) this.hooks.feedback(t('녹음 표시를 기다린 뒤 조금 더 길게 말씀하세요.','Wait for recording to start, then speak a little longer.'));
    }
    turn.blocks = [];
    this.update();
    this.hooks.update();
  }
}
