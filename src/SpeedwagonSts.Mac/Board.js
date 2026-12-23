'use strict';
const ko=navigator.language.startsWith('ko'), t=(a,b)=>ko?a:b;
document.documentElement.lang=ko?'ko':'en';
const find=s=>document.querySelector(s), state=find('#state'), notice=find('#notice'), retry=find('#retry');
const board=find('#board').getContext('2d'), ink=find('#ink'), pen=ink.getContext('2d'), tools=find('nav');
const colors=['#113135','#006b61','#007aff','#ff3b30','#ff9500'];
let color=0, width=4, points=[], pointer=null, socket, sequence=0, cleared=0, waitForFrame=false;
retry.textContent=t('다시 연결','Reconnect');
retry.onclick=connect;
for (const [index,fill] of colors.entries()){
  const btn=document.createElement('button');
  btn.setAttribute('aria-label',t('펜 색상 ','Pen color ')+(index+1));
  btn.style.background=fill;
  btn.onclick=()=>{
    color=index;
    for(const item of tools.querySelectorAll('button')) item.setAttribute('aria-pressed',String(item===btn));
  };
  tools.append(btn);
  if(index===0) btn.click();
}
const slider=document.createElement('input');
Object.assign(slider,{type:'range',min:2,max:14,value:width});
slider.setAttribute('aria-label',t('굵기','Width'));
slider.oninput=()=>width=Number(slider.value);
tools.append(slider);
function connect(){
  const key=location.hash.slice(1);
  if(!/^[0-9A-F]{48}$/.test(key)){state.textContent=t('유효한 초대 링크가 필요합니다','Invitation required');return}
  retry.hidden=true;
  state.textContent=t('연결 중…','Connecting…');
  const ws=socket=new WebSocket((location.protocol==='https:'?'wss://':'ws://')+location.host+'/board');
  ws.onopen=()=>ws.send(key);
  ws.onmessage=async ({data})=>{
    if(ws!==socket) return;
    if(typeof data==='string'){
      if(data!=='view' && data!=='draw') {
        try { room.receive(JSON.parse(data)) } catch { ws.close() }
        return;
      }
      const edit=data==='draw';
      state.textContent=edit?t('함께 그리기','Drawing enabled'):t('보기 전용','View only');
      notice.textContent=edit?t('마우스나 손가락으로 보드 위에 그리세요.','Draw with a mouse or touch.'):t('발표자가 공유한 보드입니다.','Live board shared by the presenter.');
      ink.hidden=tools.hidden=!edit;
      ws.send(JSON.stringify({type:'join'}));
      return;
    }
    const id=++sequence;
    const bitmap=await createImageBitmap(data);
    if(ws===socket && ws.readyState===WebSocket.OPEN && id>cleared){
      cleared=id;
      board.drawImage(bitmap,0,0,1280,720);
      if(pointer===null && waitForFrame){pen.clearRect(0,0,1280,720);waitForFrame=false}
    }
    bitmap.close();
  };
  ws.onclose=()=>{
    if(ws!==socket) return;
    room.leave();
    board.clearRect(0,0,1280,720);pen.clearRect(0,0,1280,720);
    pointer=null;points=[];ink.hidden=tools.hidden=true;
    state.textContent=t('연결 종료','Disconnected');notice.textContent=t('공유가 끝났거나 연결이 끊겼습니다.','Sharing has stopped or the connection was lost.');
    retry.hidden=false;
  };
}
function flush(){
  if(points.length && socket.readyState===WebSocket.OPEN)
    socket.send(JSON.stringify({color,width,points}));
}
function move(e){
  if(e.pointerId!==pointer) return;
  const rect=ink.getBoundingClientRect(), clamp=n=>Math.round(Math.max(0,Math.min(1,n))*10000)/10000;
  const x=clamp((e.clientX-rect.left)/rect.width), y=clamp((e.clientY-rect.top)/rect.height);
  const last=points.at(-1) || [x,y];
  pen.beginPath();pen.lineCap='round';pen.strokeStyle=colors[color];pen.lineWidth=width*1280/960;
  pen.moveTo(last[0]*1280,last[1]*720);pen.lineTo(x*1280,y*720);pen.stroke();
  points.push([x,y]);
  if(points.length===64){flush();points=[[x,y]]}
}
ink.onpointerdown=e=>{
  if(pointer!==null || e.button!==0) return;
  pointer=e.pointerId;ink.setPointerCapture(pointer);move(e);
};
ink.onpointermove=move;
ink.onpointerup=ink.onpointercancel=ink.onlostpointercapture=e=>{
  if(e.pointerId!==pointer) return;
  flush();points=[];pointer=null;waitForFrame=true;
};
window.addEventListener('DOMContentLoaded',connect);
window.addEventListener('pagehide',()=>{room.leave();socket?.close()});
window.addEventListener('pageshow',e=>{if(e.persisted) connect()});
