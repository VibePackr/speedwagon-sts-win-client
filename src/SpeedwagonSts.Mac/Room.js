'use strict';

const room = (() => {
  const people = find('#people'), profile = find('#profile'), dialog = find('dialog');
  const picture = find('#photo'), name = find('#name'), note = find('#profileNote');
  const language = find('#language'), source = find('#source'), listen = find('#listen');
  const feed = find('#feed'), hint = find('#hint'), text = find('#text'), replies = find('#replies');
  const synth = window.speechSynthesis;
  let me = '', speaker = '', roster = [], photo = '', editID = 0, selected = '', permit = '', choices = [];
  let reading = false, pending = '', sent = '', queued = 0, speechEpoch = 0;

  const label = (id, a, b) => find('#'+id).textContent = t(a,b);
  label('profile','내 프로필','Profile');
  label('profileTitle','이 방의 내 프로필','My profile for this room');
  label('remove','사진 지우기','Remove photo');
  label('cancel','취소','Cancel');
  label('apply','방에 적용','Apply to room');
  label('title','통역 자막','Interpreted captions');
  label('sourceLabel','답변 언어','Reply in');
  label('send','전송','Send');
  label('privacy','글과 눌러서 녹음한 음성은 진행자 Mac에 전송됩니다. 이름과 발언은 방 자막과 대화 보고서에 포함됩니다.',
                  'Text and held voice clips go to the host Mac. Your name and words appear in room captions and the meeting report.');
  name.placeholder = t('이름 · 선택 사항','Name · optional');
  text.placeholder = t('글로 답하기','Type a reply');
  for (const [item, title] of [[name,name.placeholder],[text,text.placeholder],
      [picture,t('프로필 사진 선택','Choose a photo')],[language,t('자막 언어','Caption language')],
      [people,t('참가자','Participants')]]) item.setAttribute('aria-label',title);

  function send(packet) {
    if (!me || socket?.readyState !== WebSocket.OPEN) return false;
    socket.send(JSON.stringify(packet));
    return true;
  }
  function feedback(value) {
    const status = find('#feedback');
    status.hidden = !value;
    status.textContent = value;
  }
  function avatar(person) {
    if (!person?.pixels) {
      const badge = document.createElement('span');
      badge.className = 'avatar';
      badge.textContent = [...(person?.name || '?')][0].toUpperCase();
      return badge;
    }
    const bytes = Uint8ClampedArray.from(atob(person.pixels), c => c.charCodeAt(0));
    const canvas = document.createElement('canvas');
    canvas.width = canvas.height = 64;
    canvas.className = 'avatar';
    canvas.getContext('2d').putImageData(new ImageData(bytes,64,64),0,0);
    return canvas;
  }
  function renderPeople() {
    people.replaceChildren();
    people.hidden = roster.length === 0;
    for (const person of roster) {
      const item = document.createElement('div'), title = document.createElement('span');
      item.className = person.id === speaker ? 'person speaking' : 'person';
      title.dir = 'auto';
      title.textContent = person.name + (person.id === 'host' ? t(' · 진행자',' · Host') : person.id === me ? t(' · 나',' · You') : '');
      if (person.id === speaker) title.textContent += t(' · 발언 중',' · Speaking');
      item.append(avatar(person),title);
      people.append(item);
    }
    // Drop pictures attached to earlier captions when the owner leaves or removes them.
    for (const item of feed.querySelectorAll('.turn')) {
      const person = roster.find(p => p.id === item.dataset.speaker);
      item.firstChild.replaceWith(avatar(person || {name:item.lastChild.textContent}));
    }
  }
  function preview() {
    find('#preview').replaceChildren(avatar({name:name.value || 'G',pixels:photo}));
    find('#remove').disabled = !photo;
  }
  profile.onclick = () => {
    const current = roster.find(p => p.id === me);
    name.value = current?.name || '';
    photo = current?.pixels || '';
    picture.value = '';
    note.textContent = t('이름과 64×64 사진을 이 방에 공유합니다. 원본과 위치 정보는 기기에 남습니다.',
                         'Share your name and a 64×64 photo with this room. The original and its metadata stay on your device.');
    find('#apply').disabled = false;
    preview();
    dialog.showModal();
  };
  name.oninput = preview;
  find('#cancel').onclick = () => dialog.close();
  dialog.onclose = () => { editID++; picture.value = ''; photo = ''; name.value = ''; preview() };
  find('#remove').onclick = () => { editID++; photo = ''; picture.value = ''; find('#apply').disabled = false; preview() };
  picture.onchange = async () => {
    const file = picture.files[0], current = ++editID;
    if (!file) return;
    find('#apply').disabled = true;
    let image;
    try {
      if (!['image/png','image/jpeg','image/webp'].includes(file.type) || file.size > 12*1024*1024) throw Error();
      image = await createImageBitmap(file);
      if (editID !== current) return;
      const canvas = document.createElement('canvas');
      canvas.width = canvas.height = 64;
      const ctx = canvas.getContext('2d',{alpha:false});
      const size = Math.min(image.width,image.height);
      ctx.fillStyle = '#fff'; ctx.fillRect(0,0,64,64);
      ctx.drawImage(image,(image.width-size)/2,(image.height-size)/2,size,size,0,0,64,64);
      photo = encodeBytes(ctx.getImageData(0,0,64,64).data);
      preview();
    } catch {
      if (editID === current) note.textContent = t('12 MB 이하 JPEG, PNG, WebP를 선택하세요.','Choose a JPEG, PNG or WebP up to 12 MB.');
    } finally {
      image?.close();
      if (editID === current) find('#apply').disabled = false;
    }
  };
  find('#editProfile').onsubmit = event => {
    event.preventDefault();
    if (send({type:'profile',name:name.value.trim(),pixels:photo})) find('#apply').disabled = true;
  };

  function voiceFor(code) {
    const tag = choices.find(item => item.code === code)?.tag?.toLowerCase();
    if (!tag || !synth || !window.SpeechSynthesisUtterance) return null;
    const voices = synth.getVoices().filter(v => v.localService === true);
    const locale = v => v.lang.toLowerCase().replaceAll('_','-');
    const exact = voices.find(v => locale(v) === tag);
    if (exact) return exact;
    if (tag === 'zh-tw') return voices.find(v => /^zh-hant/.test(locale(v)));
    if (tag === 'zh-cn') return voices.find(v => /^zh-hans/.test(locale(v)));
    if (tag === 'kk-arab' || tag === 'mn-mong') return null;
    return voices.find(v => locale(v).split('-')[0] === tag.split('-')[0]);
  }
  function silence() {
    if (queued > 0) synth?.cancel();
    queued = 0;
    speechEpoch++;
  }
  function updateVoice() {
    const voice = voiceFor(selected);
    if (!voice) { reading = false; silence() }
    listen.disabled = !voice;
    listen.setAttribute('aria-pressed',String(reading));
    listen.textContent = reading ? t('듣기 중지','Mute') : t('듣기','Listen');
    hint.textContent = !selected ? t('자막을 받으려면 언어를 선택하세요.','Choose a language to receive captions.')
      : !voice ? t('이 기기에 해당 음성이 없어 자막만 표시합니다.','No local voice for this language. Captions only.')
      : reading ? t('기기 음성 재생 중 · 이어폰을 권장합니다.','Local speech on · Headphones recommended.')
      : t('듣기를 켜면 기기에 내장된 음성으로 읽습니다.','Listen uses a voice installed on this device.');
  }
  function read(value) {
    if (!reading || talk.active || !value) return;
    const voice = voiceFor(selected);
    if (!voice) { updateVoice(); return }
    if (queued >= 3) silence();
    const utterance = new SpeechSynthesisUtterance(value);
    utterance.voice = voice;
    utterance.lang = voice.lang;
    const epoch = speechEpoch;
    queued++;
    utterance.onend = utterance.onerror = event => {
      if (epoch !== speechEpoch) return;
      queued = Math.max(0,queued-1);
      if (event.type === 'error') { reading = false; silence(); updateVoice(); hint.textContent = t('음성을 재생하지 못했습니다.','Speech unavailable.') }
    };
    synth.speak(utterance);
  }
  listen.onclick = () => { reading = !reading; if (!reading) silence(); updateVoice() };
  synth?.addEventListener('voiceschanged',updateVoice);
  language.onchange = () => {
    reading = false;
    selected = '';
    silence();
    feed.replaceChildren();
    updateVoice();
    send({type:'listen',code:language.value});
  };
  function caption(data) {
    if (!selected || data.code !== selected || (data.replies && data.replies !== permit)) return;
    const item = document.createElement('article'), turn = document.createElement('div');
    const person = roster.find(p => p.id === data.speaker);
    turn.className = 'turn';
    turn.dataset.speaker = data.speaker;
    const author = document.createElement('span'), message = document.createElement('div');
    author.dir = message.dir = 'auto';
    author.textContent = data.name + (data.speaker === 'host' ? t(' · 진행자',' · Host') : '');
    turn.append(avatar(person || {name:data.name}),author);
    item.append(turn,message);
    message.lang = choices.find(c => c.code === data.code)?.tag || '';
    message.textContent = data.text || t('번역을 받지 못했습니다.','Translation unavailable.');
    for (const value of data.hints || []) {
      const line = document.createElement('small');
      line.className = 'quantity';
      line.dir = 'ltr';
      line.textContent = value;
      item.append(line);
    }
    if (data.speaker === me) item.className = 'mine';
    feed.append(item);
    while (feed.children.length > 80) feed.firstChild.remove();
    feed.scrollTop = feed.scrollHeight;
    if (data.speaker !== me) read(data.text);
  }

  const spoken = () => choices.some(c => c.code === source.value && c.spoken);
  const talk = new TurnInput(find('#talk'), {
    allowed: () => !!(permit && !pending && spoken()),
    spoken, silence, feedback,
    busy: () => !!speaker && speaker !== me,
    update: controls,
    send: packet => {
      if (packet.type === 'voice') submit(packet);
      else send({...packet,code:source.value,permit});
    }
  });
  function controls() {
    source.disabled = !!talk.active || !!pending;
    find('#send').disabled = !!talk.active || !!pending || !text.value.trim();
    talk.update();
  }
  function submit(packet) {
    if (!permit || pending || !send({...packet,code:source.value,permit})) return;
    pending = packet.type;
    sent = text.value;
    feedback(t('전송 중…','Sending…'));
    controls();
  }
  find('#compose').onsubmit = event => {
    event.preventDefault();
    if (!talk.active && text.value.trim()) submit({type:'text',text:text.value.trim()});
  };
  source.onchange = controls;
  text.oninput = controls;
  const errors = {
    busy:t('다른 발언을 처리하고 있어요. 잠시 후 다시 시도하세요.','Busy, try again shortly.'),
    silent:t('말소리가 잘 들리지 않았습니다.','Speech was unclear. Please try again.'),
    expired:t('발언 시간이 지났습니다. 다시 눌러 주세요.','Turn expired. Press again.'),
    unavailable:t('진행자 Mac에서 처리할 수 없습니다.','Host processing unavailable.'),
    invalid:t('답변 내용을 확인하세요.','Please check your message.'),
    disabled:t('지금은 답변할 수 없습니다.','Replies are unavailable.')
  };
  function offer(data) {
    const previous = source.value;
    const next = data.replies || '';
    if (permit !== next) {
      talk.reset();
      pending = sent = text.value = speaker = '';
      feedback('');
      renderPeople();
    }
    permit = next;
    choices = data.choices;
    selected = data.selected || '';
    if (!selected) { silence(); reading = false; feed.replaceChildren() }
    find('aside').hidden = !choices.length;
    replies.hidden = !permit;
    language.replaceChildren(new Option(t('자막 끄기','Captions off'),''));
    source.replaceChildren();
    const display = window.Intl?.DisplayNames && new Intl.DisplayNames([navigator.language],{type:'language'});
    for (const item of choices) {
      let title;
      try { title = display?.of(item.tag) } catch {}
      const label = title && title !== item.tag ? title : item.name;
      language.add(new Option(label,item.code));
      source.add(new Option(label,item.code));
    }
    language.value = selected;
    const local = navigator.language.split('-')[0];
    source.value = [previous,local,'en'].find(code => choices.some(c => c.code === code)) || '';
    updateVoice();
    controls();
  }
  function receive(data) {
    switch (data.type) {
      case 'joined': me = data.id; speaker = data.speaking; profile.hidden = false; controls(); break;
      case 'people': roster = data.people; renderPeople(); break;
      case 'profile':
        if (data.ok) dialog.close();
        else { note.textContent = t('잠시 후 다시 시도하세요.','Try again in a moment.'); find('#apply').disabled = false }
        break;
      case 'languages': offer(data); break;
      case 'listening':
        if (language.value !== data.code) break;
        selected = data.code;
        updateVoice();
        break;
      case 'caption': caption(data); break;
      case 'speaking':
        speaker = data.id;
        if (speaker === me && me) talk.speaking(true);
        else if (!speaker || talk.active?.opening) talk.speaking(false);
        renderPeople();
        controls();
        break;
      case 'reply':
        if (!permit) break;
        if (data.status === 'ok') {
          if (pending === 'text' && text.value === sent) text.value = '';
          feedback(t('전송됨 · ','Sent · ') + data.text);
        } else {
          talk.end(false);
          feedback(errors[data.status] || errors.invalid);
        }
        pending = sent = '';
        controls();
        break;
    }
  }
  function leave() {
    me = speaker = '';
    roster = [];
    if (dialog.open) dialog.close();
    profile.hidden = true;
    talk.reset();
    offer({choices:[]});
    renderPeople();
    text.value = '';
    feedback('');
  }
  return {receive,leave};
})();
