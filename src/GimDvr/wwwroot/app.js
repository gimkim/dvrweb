'use strict';
const $=s=>document.querySelector(s), esc=s=>String(s??'').replace(/[&<>"']/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]));
let me,cameras=[],page='live',players=[],liveTimers=[],clips=[],clipIndex=0,refreshTimer,toastTimer;
const androidApp=/GimDvrAndroid/.test(navigator.userAgent);if(androidApp)document.documentElement.classList.add('android-app');
const liveSessions=new Map();let viewPrefs={};let singleId=new URLSearchParams(location.hash.slice(1)).get('camera');if(singleId)page='single';
function loadViewPrefs(){try{const value=JSON.parse(localStorage.getItem('gimdvr.viewing.'+me.id)||'{}');viewPrefs=value&&typeof value==='object'&&!Array.isArray(value)?value:{};}catch{viewPrefs={};}}
function isViewing(id){return viewPrefs[id]!==false;}
function saveViewPrefs(){try{localStorage.setItem('gimdvr.viewing.'+me.id,JSON.stringify(viewPrefs));}catch{toast('อุปกรณ์ไม่อนุญาตให้จำสถานะการดู');}}
const roles={admin:'ผู้ดูแล',operator:'ผู้ควบคุม',viewer:'ผู้ดู'};
async function api(path,method='GET',body){const r=await fetch(`api/${path}`,{method,headers:{'Content-Type':'application/json','X-DVR-Request':'1'},body:body===undefined?undefined:JSON.stringify(body)});if(r.status===401&&path!=='login'){signedOut();throw Error('กรุณาเข้าสู่ระบบอีกครั้ง');}let data;try{data=await r.json();}catch{data={};}if(!r.ok)throw Object.assign(Error(data.error||`คำขอไม่สำเร็จ (${r.status})`),{status:r.status});return data;}
function toast(message){$('#toast').textContent=message;$('#toast').hidden=false;clearTimeout(toastTimer);toastTimer=setTimeout(()=>$('#toast').hidden=true,6000);}
function stopLive(preserveRecordingExport=false){stopRecordingRefresh(preserveRecordingExport);window.exitLiveFullscreen?.();closeFloatingControls();document.body.appendChild($('#controls'));liveSessions.forEach(s=>s.destroy());liveSessions.clear();players.forEach(p=>p.destroy());players=[];liveTimers.forEach(clearInterval);liveTimers=[];document.querySelectorAll('.live-video').forEach(v=>{v.pause();v.removeAttribute('src');v.load();});clearInterval(refreshTimer);}
function signedOut(){stopLive();document.body.classList.remove('single-view');$('#shell').hidden=true;$('#login').hidden=false;me=null;}
async function start(){try{me=await api('me');loadViewPrefs();$('#login').hidden=true;$('#shell').hidden=false;$('#accountButton').textContent=`${me.username} · ${roles[me.role]}`;document.querySelectorAll('.admin-only').forEach(e=>e.hidden=me.role!=='admin');await navigate(page);}catch{signedOut();}}
$('#loginForm').addEventListener('submit',async e=>{e.preventDefault();const button=e.target.querySelector('button');button.disabled=true;$('#loginError').textContent='';try{const f=new FormData(e.target);await api('login','POST',{username:f.get('username'),password:f.get('password'),rememberDevice:androidApp});e.target.reset();window.GimDvrAndroid?.flushCookies();await start();}catch(err){$('#loginError').textContent=err.message;}finally{button.disabled=false;}});
$('#logout').onclick=async()=>{try{await api('logout','POST');window.GimDvrAndroid?.flushCookies();signedOut();}catch(e){toast('ออกจากระบบไม่สำเร็จ: '+e.message);}};
document.querySelectorAll('[data-page]').forEach(b=>b.onclick=()=>{history.pushState({},'',location.pathname+location.search);navigate(b.dataset.page).catch(e=>toast(e.message));});
document.querySelectorAll('[data-close]').forEach(b=>b.onclick=()=>document.getElementById(b.dataset.close).close());
$('#playVideo').addEventListener('error',()=>toast('เล่นคลิปไม่ได้: ตรวจสอบการเชื่อมต่อและการรองรับ H.265 ของอุปกรณ์ หรือดาวน์โหลดไปเปิดด้วยแอพที่รองรับ'));
$('#player').addEventListener('close',()=>{$('#playVideo').pause();$('#playVideo').removeAttribute('src');$('#playVideo').load();});
setInterval(()=>{$('#clock').textContent=new Date().toLocaleString('th-TH',{day:'numeric',month:'short',hour:'2-digit',minute:'2-digit',second:'2-digit'});},1000);
function title(name,sub,action=''){return `<div class="page-title"><div><h1>${name}</h1><p>${sub}</p></div>${action}</div>`;}
async function navigate(next,id=singleId){if((page==='live'||page==='single')&&(next==='live'||next==='single')&&document.querySelector('.live-grid')&&(next!==page||id!==singleId)){page=next;singleId=id;applyLiveLayout(next==='single'?id:null);return;}stopLive();page=next;singleId=id;document.body.classList.toggle('single-view',page==='single');document.querySelectorAll('[data-page]').forEach(b=>b.classList.toggle('active',b.dataset.page===page));$('#main').innerHTML='<p class="muted">กำลังโหลด…</p>';cameras=await api('cameras');if(page==='live')renderLive();if(page==='single')renderSingle();if(page==='cameras')renderCameras();if(page==='recordings')renderRecordings();if(page==='users')await renderUsers();if(page==='system')await renderSystem();}
function openSingle(id){history.pushState({camera:id},'', '#camera='+encodeURIComponent(id));navigate('single',id).catch(e=>toast(e.message));if(androidApp||window.matchMedia?.('(pointer:coarse)').matches){document.querySelector('.single-camera [data-live-fullscreen]')?.click();}}
function showOverview(){history.pushState({},'',location.pathname+location.search);navigate('live').catch(e=>toast(e.message));}
window.addEventListener('popstate',()=>{const id=new URLSearchParams(location.hash.slice(1)).get('camera');if(me)navigate(id?'single':'live',id).catch(e=>toast(e.message));});
function renderLive(){
 document.body.classList.remove('single-view');
 $('#main').innerHTML=title('ภาพสด','ควบคุมแต่ละกล้อง หรือเลือกชื่อกล้องเพื่อดูเดี่ยว')+`<div class="live-grid">${cameras.map(c=>`<article class="camera-card" data-id="${esc(c.id)}" data-viewing="${c.enabled&&isViewing(c.id)}"><div class="single-top"><button data-back-overview>← กล้องทั้งหมด</button><h2>${esc(c.name)}</h2></div><div class="camera-top"><div class="camera-heading"><button type="button" class="view-toggle" data-view-toggle="${esc(c.id)}" role="switch" aria-checked="${c.enabled&&isViewing(c.id)}" aria-label="ดูภาพ ${esc(c.name)}" ${c.enabled?'':'disabled'} title="เปิด/ปิดการดูภาพ"><svg xmlns="http://www.w3.org/2000/svg" width="22" height="22" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" aria-hidden="true" focusable="false"><path d="M12 3v9M6.34 5.66a8 8 0 1 0 11.32 0"/></svg></button><h3><button class="camera-open" data-open-camera="${esc(c.id)}" ${c.enabled?'':'disabled'}>${esc(c.name)} ↗</button></h3></div><span class="tag ${c.recordingEnabled?'recording':'off'}">${c.recordingEnabled?'● REC':'ไม่ได้บันทึก'}</span></div><div class="video-wrap"><button type="button" class="live-back-overview" data-back-overview aria-label="กลับหน้ารวมกล้อง">← กล้องทั้งหมด</button><video id="v-${esc(c.id)}" class="live-video" muted autoplay playsinline disablepictureinpicture disableremoteplayback></video><div class="live-starting" role="status" aria-label="กำลังเริ่มภาพสด"><span class="live-starting-ring" aria-hidden="true"></span><span>กำลังเริ่มภาพสด</span></div><div class="live-actions">${me.role!=='viewer'&&c.enabled?`<button data-control="${esc(c.id)}" aria-label="ควบคุมกล้อง">✥</button>`:''}<button type="button" class="live-listen" data-live-mute aria-label="เปิดฟังเสียงกล้อง" aria-pressed="false" title="เปิดฟังเสียงกล้อง">ฟังเสียง</button><button type="button" class="live-snapshot" data-live-snapshot aria-label="เซฟภาพปัจจุบัน" title="เซฟภาพปัจจุบัน"><svg viewBox="0 0 24 24" width="22" height="22" fill="none" stroke="currentColor" stroke-width="2" aria-hidden="true"><path d="M8 5l2-2h4l2 2h5v16H3V5z"/><circle cx="12" cy="12" r="4"/></svg></button><button data-live-fullscreen aria-label="เต็มจอ">⛶</button></div><div class="video-status"></div></div><div class="camera-bottom">${me.role!=='viewer'&&c.enabled?`<button data-control="${esc(c.id)}">ควบคุม ↗</button>`:''}<button type="button" class="live-listen" data-live-mute aria-label="เปิดฟังเสียงกล้อง" aria-pressed="false" title="เปิดฟังเสียงกล้อง">ฟังเสียง</button><button type="button" class="live-snapshot" data-live-snapshot aria-label="เซฟภาพปัจจุบัน" title="เซฟภาพปัจจุบัน"><svg viewBox="0 0 24 24" width="22" height="22" fill="none" stroke="currentColor" stroke-width="2" aria-hidden="true"><path d="M8 5l2-2h4l2 2h5v16H3V5z"/><circle cx="12" cy="12" r="4"/></svg></button></div></article>`).join('')}</div>`;
 document.querySelectorAll('[data-open-camera]').forEach(b=>b.onclick=()=>openSingle(b.dataset.openCamera));
 document.querySelectorAll('[data-view-toggle]').forEach(b=>b.onclick=()=>toggleViewing(b.dataset.viewToggle));
 document.querySelectorAll('[data-back-overview]').forEach(b=>b.onclick=showOverview);
 document.querySelectorAll('.live-grid .video-wrap').forEach(w=>players.push(bindLiveControls(w)));
 bindCameraButtons();
 cameras.filter(c=>c.enabled&&isViewing(c.id)).forEach(c=>connectLive(c).catch(e=>liveMessage(c.id,e.message)));
}
function renderSingle(){renderLive();applyLiveLayout(singleId);}
function applyLiveLayout(id){
 const selected=cameras.find(c=>c.id===id&&c.enabled);if(id&&!selected){showOverview();return;}
 window.exitLiveFullscreen?.();closeFloatingControls();document.body.appendChild($('#controls'));
 document.body.classList.toggle('single-view',!!selected);
 document.querySelectorAll('[data-page]').forEach(b=>b.classList.toggle('active',!selected&&b.dataset.page==='live'));
 document.querySelectorAll('.live-grid .camera-card').forEach(card=>{
  const focused=card.dataset.id===selected?.id;card.classList.toggle('single-camera',focused);card.classList.toggle('background-camera',!!selected&&!focused);card.inert=!!selected&&!focused;
  card.dataset.viewing=String(focused||isViewing(card.dataset.id)&&cameras.find(c=>c.id===card.dataset.id)?.enabled);
 });
 // A camera explicitly disabled in overview is only opened temporarily for single view.
 cameras.filter(c=>c.id!==selected?.id&&!isViewing(c.id)).forEach(c=>{liveSessions.get(c.id)?.destroy();liveMessage(c.id,'');});
 if(selected){
  if(!liveSessions.has(selected.id))connectLive(selected,'focus').catch(e=>liveMessage(selected.id,e.message));
  if(me.role!=='viewer'){document.querySelector('.single-camera .video-wrap').appendChild($('#controls'));}
 }
}
function liveMessage(id,text){const card=document.querySelector(`.camera-card[data-id="${id}"]`);if(card)card.querySelector('.video-status').textContent=text==='buffering'?'':text;}
function toggleViewing(id){
 const c=cameras.find(c=>c.id===id);if(!c?.enabled)return;
 viewPrefs[id]=!isViewing(id);saveViewPrefs();const viewing=isViewing(id);
 const card=document.querySelector(`.camera-card[data-id="${id}"]`);card.dataset.viewing=String(viewing);
 card.querySelector('[data-view-toggle]').setAttribute('aria-checked',String(viewing));
 if(viewing)connectLive(c).catch(e=>liveMessage(id,e.message));
 else{if(talk?.cameraId===id)stopTalk();liveSessions.get(id)?.destroy();liveMessage(id,'');}
}
async function connectLive(c,mode='overview'){
 liveSessions.get(c.id)?.destroy();const video=document.getElementById(`v-${c.id}`);if(!video||(mode==='overview'&&!isViewing(c.id)))return;
 let active=true,hls=null,heartbeat=null,retry=null;
 video.dataset.starting='true';
 const playing=()=>{video.dataset.starting='false';liveMessage(c.id,'live');},waiting=()=>liveMessage(c.id,'buffering');
 const session={destroy(){if(!active)return;active=false;video.dataset.starting='false';clearInterval(heartbeat);clearTimeout(retry);hls?.destroy();video.removeEventListener('playing',playing);video.removeEventListener('waiting',waiting);video.removeAttribute('src');video.load();if(liveSessions.get(c.id)===session)liveSessions.delete(c.id);}};
 liveSessions.set(c.id,session);video.addEventListener('playing',playing);video.addEventListener('waiting',waiting);
 const watch=()=>api(`cameras/${c.id}/watch?mode=overview`,'POST');
 try{await watch();if(!active)return;
 heartbeat=setInterval(()=>{if(active)watch().catch(()=>{});},3000);
 hls=startLiveStream(video,c.id,message=>{if(active){if(message!=='buffering')video.dataset.starting='false';liveMessage(c.id,message);}});
 }catch(e){if(!active)return;session.destroy();throw e;}
}
window.onLiveFullscreenChanged=wrap=>{closeFloatingControls();(wrap||(page==='single'?document.querySelector('.single-camera .video-wrap'):null)||document.body).appendChild($('#controls'));};
window.gimDvrSuspend=()=>{stopLive(true);};
window.gimDvrResume=()=>{if(me&&(page==='live'||page==='single')){stopLive();page==='single'?renderSingle():renderLive();}};


function bindCameraButtons(){const add=$('#addCamera');if(add)add.onclick=()=>editCamera();document.querySelectorAll('[data-edit]').forEach(b=>b.onclick=()=>editCamera(cameras.find(c=>c.id===b.dataset.edit)));document.querySelectorAll('[data-control]').forEach(b=>b.onclick=()=>showControls(cameras.find(c=>c.id===b.dataset.control)));document.querySelectorAll('[data-snapshot]').forEach(b=>b.onclick=()=>window.open(`api/cameras/${b.dataset.snapshot}/snapshot`,'_blank','noopener'));}
function renderCameras(){$('#main').innerHTML=title('จัดการกล้อง','การเชื่อมต่อและการบันทึก แยกตั้งค่าสำหรับแต่ละกล้อง','<button id="addCamera" class="primary">＋ เพิ่มกล้อง</button>')+`<div class="panel table-wrap"><table><thead><tr><th>กล้อง</th><th>การเชื่อมต่อ</th><th>โฟลเดอร์บันทึกบน NAS</th><th>เก็บย้อนหลัง</th><th>สถานะ</th><th></th></tr></thead><tbody>${cameras.map(c=>`<tr><td><strong>${esc(c.name)}</strong><br><small>${esc(c.driver)}</small></td><td>${esc(c.host)}:${c.rtspPort}</td><td class="path">${esc(c.recordingRoot||'ยังไม่ได้ตั้งโฟลเดอร์')}</td><td>${c.retentionDays?c.retentionDays+' วัน':'ไม่จำกัด'}</td><td>${c.recordingEnabled?'<span class="tag recording">เปิดบันทึก</span>':'<span class="tag off">ปิดบันทึก</span>'}</td><td><button data-edit="${c.id}">ตั้งค่า</button></td></tr>`).join('')}</tbody></table></div><p class="note">วิดีโอแบ่งเป็นไฟล์ละ 1 นาที แอปสร้างโฟลเดอร์ย่อยแยกกล้องให้ · ไม่จำกัด = ไม่ลบตามอายุ · ปิดการบันทึกไม่ลบไฟล์เดิม</p>`;bindCameraButtons();}
function editor(html,onSubmit){const form=$('#editorForm');form.innerHTML=html;form.onsubmit=async e=>{e.preventDefault();const save=form.querySelector('[type=submit]');save.disabled=true;try{await onSubmit(new FormData(form));$('#editor').close();}catch(err){form.querySelector('.error').textContent=err.message;}finally{save.disabled=false;}};form.querySelectorAll('[data-cancel]').forEach(b=>b.onclick=()=>$('#editor').close());$('#editor').showModal();}
function editCamera(c){const current=c||{name:'',driver:'vstarcam',host:'',httpPort:80,rtspPort:10554,rtspPath:'/tcp/av0_0',username:'admin',enabled:true,recordingEnabled:false,recordingRoot:'',retentionDays:null};editor(`<div class="dialog-title"><h2>${c?'ตั้งค่ากล้อง':'เพิ่มกล้อง'}</h2><button type="button" class="quiet" data-cancel>✕</button></div><div class="form-grid"><label>ชื่อกล้อง<input name="name" value="${esc(current.name)}" maxlength="80" required></label><label>ชนิดกล้อง<select name="driver"><option value="vstarcam" ${current.driver==='vstarcam'?'selected':''}>VStarcam</option><option value="rtsp" ${current.driver==='rtsp'?'selected':''}>RTSP ทั่วไป (ดูภาพ/บันทึก)</option></select></label><label>IP กล้องใน LAN<input name="host" value="${esc(current.host)}" placeholder="192.168.1.40" required></label><label>MAC address<input name="macAddress" value="${esc(current.macAddress||'')}" placeholder="D4-8A-3B-66-78-83"></label><label>UID (ถ้ามี)<input name="uid" value="${esc(current.uid||'')}"></label><label>พอร์ตเว็บ / CGI<input name="httpPort" type="number" min="1" max="65535" value="${current.httpPort}" required></label><label>พอร์ต RTSP<input name="rtspPort" type="number" min="1" max="65535" value="${current.rtspPort}" required></label><label class="wide">RTSP path<input name="rtspPath" value="${esc(current.rtspPath)}" required></label><label>ชื่อผู้ใช้กล้อง<input name="username" value="${esc(current.username)}" autocomplete="off" required></label><label>รหัสกล้อง ${c?'(เว้นว่างเพื่อใช้เดิม)':''}<input name="password" type="password" autocomplete="new-password" ${c?'':'required'}></label><label class="check wide"><input name="enabled" type="checkbox" ${current.enabled?'checked':''}> เปิดใช้งานกล้อง</label><div class="form-section">การบันทึกบนเซิร์ฟเวอร์ · ไฟล์ละ 1 นาที</div><label class="wide">โฟลเดอร์บันทึกบน NAS<input name="recordingRoot" value="${esc(current.recordingRoot)}" placeholder="D:\Camera หรือ \\server\share\camera"><small>ใช้ path ของเครื่อง NAS บัญชีแอปต้องมีสิทธิ์เขียน แอปจะสร้างโฟลเดอร์ย่อยของกล้อง</small></label><label>เก็บย้อนหลัง<select name="retentionMode"><option value="unlimited" ${!current.retentionDays?'selected':''}>ไม่จำกัด</option><option value="days" ${current.retentionDays?'selected':''}>กำหนดจำนวนวัน</option></select></label><label>จำนวนวัน<input name="retentionDays" type="number" min="1" max="36500" value="${current.retentionDays||30}"></label><label class="check wide"><input name="recordingEnabled" type="checkbox" ${current.recordingEnabled?'checked':''}> เปิดบันทึกหลังบันทึกการตั้งค่า</label></div><p class="error" role="alert"></p><div class="actions">${c?'<button id="deleteCamera" type="button" class="danger">ลบรายการกล้อง</button>':''}<button type="button" data-cancel>ยกเลิก</button><button class="primary" type="submit">บันทึกการตั้งค่า</button></div>`,async f=>{const camera={...current,name:f.get('name').trim(),driver:f.get('driver'),host:f.get('host').trim(),uid:f.get('uid').trim(),macAddress:f.get('macAddress').trim(),httpPort:Number(f.get('httpPort')),rtspPort:Number(f.get('rtspPort')),rtspPath:f.get('rtspPath').trim(),username:f.get('username'),enabled:f.has('enabled'),recordingEnabled:f.has('recordingEnabled'),recordingRoot:f.get('recordingRoot').trim(),retentionDays:f.get('retentionMode')==='days'?Number(f.get('retentionDays')):null};delete camera.status;await api('cameras','POST',{camera,password:f.get('password')||null});toast('บันทึกการตั้งค่ากล้องแล้ว');await navigate(page);});if(c)$('#deleteCamera').onclick=async()=>{if(!confirm(`ลบรายการ ${c.name}? ไฟล์วิดีโอเดิมจะยังอยู่`))return;try{await api(`cameras/${c.id}`,'DELETE');$('#editor').close();await navigate(page);}catch(e){toast(e.message);}};}
async function showControls(c){closeFloatingControls();const generation=++controlGeneration;$('#controlBody').innerHTML=`<div class="dialog-title"><h2>${esc(c.name)}</h2><button id="closeControls" class="quiet">✕</button></div><p class="muted">กำลังอ่านการตั้งค่าจากกล้อง…</p>`;$('#closeControls').onclick=closeFloatingControls;$('#controls').show();positionControls();try{const state=await api(`cameras/${c.id}/state`);if(generation!==controlGeneration||!$('#controls').open)return;if(!state.supported){$('#controlBody .muted').textContent=state.reason;return;}$('#controlBody').innerHTML=`<div class="dialog-title"><h2>${esc(c.name)}</h2><button id="closeControls" class="quiet">✕</button></div><div class="control-grid"><div><div class="dpad"><button class="up" data-command="up" aria-label="แพนขึ้น">↑</button><button class="left" data-command="left" aria-label="แพนซ้าย">←</button><button data-command="stop" aria-label="หยุด">■</button><button data-command="right" aria-label="แพนขวา">→</button><button class="down" data-command="down" aria-label="แพนลง">↓</button></div><p class="muted"><small>กดค้างเพื่อแพน</small></p></div><details class="camera-settings"><summary>ตั้งค่า</summary><div class="settings-list"><div class="settings-row"><label for="irValue">IR / โหมดกลางคืน</label><select id="irValue" data-setting="ir"><option value="1" ${state.ir==='1'?'selected':''}>เปิด / อัตโนมัติ</option><option value="0" ${state.ir==='0'?'selected':''}>ปิด</option></select></div><div class="settings-row"><label for="micValue">ไมโครโฟนกล้อง</label><input id="micValue" type="range" data-setting="microphone" min="0" max="31" value="${Number(state.microphone)||0}"><output>${Number(state.microphone)||0}</output></div><div class="settings-row"><label for="speakerValue">ลำโพงกล้อง</label><input id="speakerValue" type="range" data-setting="speaker" min="0" max="31" value="${Number(state.speaker)||0}"><output>${Number(state.speaker)||0}</output></div><small>ระดับ 0 = ปิดเสียง · การปิดไมโครโฟนมีผลกับเสียงที่กล้องส่งและบันทึก</small><label class="check"><input type="checkbox" data-setting="motion" ${state.motion==='1'?'checked':''}> ตรวจจับการเคลื่อนไหว (Motion)</label><label class="check"><input type="checkbox" data-setting="human" ${state.human==='1'?'checked':''} ${state.humanSupported?'':'disabled'}> ตรวจจับคน (Human)</label>${state.humanSupported?'':'<small>กล้องยังไม่ส่งค่าการตรวจจับคนที่รองรับ</small>'}<label class="check"><input type="checkbox" data-setting="humanFrame" ${state.humanFrame==='1'?'checked':''} ${state.humanFrameSupported?'':'disabled'}> แสดงกรอบคน (Human frame)</label><label class="check"><input type="checkbox" data-setting="tracking" ${state.tracking==='1'?'checked':''} ${state.trackingSupported?'':'disabled'}> ติดตามคน / หมุนตาม (Person tracking)</label><small>การตรวจจับในตัวกล้อง แยกจาก Motion/Human ที่ NAS วิเคราะห์ไฟล์</small></div></details></div><div class="camera-talk-control"><button id="talkButton" disabled aria-pressed="false">🎙 เริ่มพูดออกลำโพงกล้อง</button><small id="talkStatus">${isSecureContext?'กำลังตรวจช่องพูดของกล้อง…':'เข้าเว็บผ่าน HTTPS เพื่อใช้ไมโครโฟน'}</small></div><p id="controlError" class="error" role="alert"></p>`;$('#closeControls').onclick=closeFloatingControls;const send=async(action,value=0)=>{try{$('#controlError').textContent='';await api(`cameras/${c.id}/control`,'POST',{action,value});toast('กล้องตอบรับคำสั่งแล้ว');}catch(e){$('#controlError').textContent=e.message;}};bindPtz(c);makeControlsDraggable();document.querySelectorAll('[data-setting]').forEach(el=>{el.onchange=async()=>{el.disabled=true;try{await send(el.dataset.setting,el.type==='checkbox'?(el.checked?1:0):Number(el.value));const fresh=await api(`cameras/${c.id}/state`);const value=fresh[el.dataset.setting];if(el.type==='checkbox')el.checked=value==='1';}catch(e){$('#controlError').textContent=e.message;}finally{el.disabled=false;}};if(el.type==='range')el.oninput=()=>el.nextElementSibling.textContent=el.value;});const talkInfo=await api(`cameras/${c.id}/talk-capability`);if(generation!==controlGeneration||!$('#controls').open)return;const clientReason=talkClientReason();$('#talkButton').disabled=!talkInfo.supported||!!clientReason;$('#talkStatus').textContent=clientReason||talkInfo.reason||'ใช้ไมโครโฟนของเครื่องนี้ ส่งผ่านเซิร์ฟเวอร์';$('#talkButton').onclick=()=>toggleTalk(c);}catch(e){$('#controlBody').insertAdjacentHTML('beforeend',`<p class="error">${esc(e.message)}</p>`);}}
function detectionIcons(d){
 const paths={motion:'<path d="M2 12h4l3-8 6 16 3-8h4"/>',human:'<circle cx="12" cy="5" r="3"/><path d="M6 22v-7a6 6 0 0 1 12 0v7M12 15v7"/>'};
 return ['motion','human'].map(k=>{const value=d?.[k],name=k==='motion'?'Motion':'Human',state=value===true?'yes':value===false?'no':'unknown',text=value===true?'พบ':value===false?'ไม่พบในภาพที่สุ่มตรวจ':d?.state==='error'?'ตรวจไม่สำเร็จ':d?.state==='partial'?'ข้อมูลไม่ครบ':d?.state==='processing'?'กำลังตรวจ':'รอตรวจ';const label=name+': '+text;return `<span class="detect-badge ${state}" title="${esc(label)}" role="img" aria-label="${esc(label)}"><svg viewBox="0 0 24 24" aria-hidden="true">${paths[k]}</svg><small>${value===true?'✓':value===false?'−':'?'}</small></span>`;}).join('');
}
let recordingQuery=0,clipRange=null,clipFinished=false,recordingRefreshTimer;
let recordingExport=null,recordingExportTimer,recordingExportGeneration=0,recordingExportBusy=false,recordingExportFailures=0;
function stopRecordingExport(){
 clearTimeout(recordingExportTimer);recordingExportGeneration++;recordingExportBusy=false;recordingExportFailures=0;
 const old=recordingExport;recordingExport=null;if(old)api(`recording-exports/${encodeURIComponent(old)}`,'DELETE').catch(()=>{});
 if($('#downloadRecordingExport')){$('#downloadRecordingExport').hidden=true;$('#downloadRecordingExport').removeAttribute('href');}
 if($('#cancelRecordingExport'))$('#cancelRecordingExport').hidden=true;
 if($('#recordingExportStatus'))$('#recordingExportStatus').textContent='';
 if($('#exportRecordings'))$('#exportRecordings').disabled=!filteredClipIndices().length;
}
function stopRecordingRefresh(preserveExport=false){clearTimeout(recordingRefreshTimer);recordingQuery++;if(!preserveExport)stopRecordingExport();}
async function exportRecordings(){
 if(recordingExportBusy||!clipRange)return;
 if(typeof androidApp!=='undefined'&&androidApp){const v=navigator.userAgent.match(/GimDvrAndroid\/(\d+)\.(\d+)\.(\d+)/);if(!v||Number(v[1])===1&&Number(v[2])===0&&Number(v[3])<3){toast('ดาวน์โหลด MKV ต้องใช้แอป Android 1.0.3 ขึ้นไป กรุณาอัปเดต APK ผ่านเว็บ');return;}}
 const ids=filteredClipIndices().map(i=>clips[i].id);if(!ids.length)return;
 stopRecordingExport();const generation=recordingExportGeneration;
 recordingExportBusy=true;$('#exportRecordings').disabled=true;$('#cancelRecordingExport').hidden=false;
 $('#recordingExportStatus').textContent=`กำลังเตรียม ${ids.length} ไฟล์…`;
 try{
  const job=await api('recording-exports','POST',{camera:clipRange.camera,from:new Date(clipRange.from).toISOString(),to:new Date(clipRange.to).toISOString(),recordingIds:ids});
  if(generation!==recordingExportGeneration||page!=='recordings'){api(`recording-exports/${encodeURIComponent(job.id)}`,'DELETE').catch(()=>{});return;}
  recordingExport=job.id;await pollRecordingExport(generation);
 }catch(e){if(generation===recordingExportGeneration){stopRecordingExport();$('#recordingExportStatus').textContent=e.message;}}
}
async function pollRecordingExport(generation){
 if(generation!==recordingExportGeneration||!recordingExport||page!=='recordings')return;
 try{
  const job=await api(`recording-exports/${encodeURIComponent(recordingExport)}`);
  if(generation!==recordingExportGeneration||page!=='recordings')return;
  recordingExportFailures=0;
  if(job.state==='error'){stopRecordingExport();$('#recordingExportStatus').textContent=job.error||'เตรียมไฟล์ไม่สำเร็จ';return;}
  if(job.state==='ready'){
   recordingExportBusy=false;$('#exportRecordings').disabled=!filteredClipIndices().length;$('#cancelRecordingExport').hidden=true;
   const link=$('#downloadRecordingExport');link.href=`api/recording-exports/${encodeURIComponent(job.id)}/download`;link.hidden=false;
   $('#recordingExportStatus').textContent=`พร้อมดาวน์โหลด ${job.files} ไฟล์ รวม ${(job.bytes/1048576).toFixed(1)} MB · ลิงก์ใช้ได้ 1 ชั่วโมง หากยังไม่เริ่มให้กดดาวน์โหลด MKV`;
   link.click();return;
  }
  $('#recordingExportStatus').textContent=job.state==='checking'?`กำลังตรวจไฟล์ ${job.checkedFiles}/${job.files}…`:job.state==='merging'?`กำลังรวม ${job.files} ไฟล์… ${job.percent}%`:'รอคิวเตรียมไฟล์…';
 }catch(e){if(generation!==recordingExportGeneration)return;if(e.status>=400&&e.status<500&&e.status!==429||++recordingExportFailures>=5){stopRecordingExport();$('#recordingExportStatus').textContent=e.message+' · กรุณากดเตรียมไฟล์ใหม่';return;}$('#recordingExportStatus').textContent=`ตรวจสถานะไม่สำเร็จ กำลังลองใหม่… ${e.message}`;}
 if(generation===recordingExportGeneration)recordingExportTimer=setTimeout(()=>pollRecordingExport(generation),1500);
}
function updateDetectionCount(){const n=$('#detectionCount');if(n)n.textContent=`ตรวจแล้ว ${clips.filter(r=>r.detection?.state==='complete').length}/${clips.length}`;}
function filteredClipIndices(){const motion=$('#filterMotion')?.checked,human=$('#filterHuman')?.checked;return clips.flatMap((r,i)=>!motion&&!human||motion&&r.detection?.motion===true||human&&r.detection?.human===true?[i]:[]);}
function applyRecordingFilters(){
 const visible=new Set(filteredClipIndices());
 document.querySelectorAll('[data-recording-index]').forEach(row=>row.hidden=!visible.has(Number(row.dataset.recordingIndex)));
 if($('#resultCount'))$('#resultCount').textContent=`${visible.size}/${clips.length} ไฟล์`;
 if($('#playAll'))$('#playAll').disabled=!visible.size;
 if($('#exportRecordings'))$('#exportRecordings').disabled=recordingExportBusy||!visible.size;
 if($('#noFilteredClips'))$('#noFilteredClips').hidden=visible.size>0;
}
function recordingDownloadUrl(r){return `api/recordings/${encodeURIComponent(r.id)}/download`;}
function scheduleDetectionRefresh(generation,filter){
 if(generation!==recordingQuery||page!=='recordings'||!clips.some(r=>r.detection?.state!=='complete'))return;
 recordingRefreshTimer=setTimeout(async()=>{
  if(generation!==recordingQuery||page!=='recordings')return;
  try{
   if(!document.hidden){
    const updates=new Map();
    for(let offset=0;;offset+=1000){
     const batch=await api('recording-range?'+new URLSearchParams({...filter,offset}));
     if(generation!==recordingQuery||page!=='recordings')return;
     for(const r of batch)updates.set(r.id,r.detection);
     if(batch.length<1000)break;
    }
    clips.forEach((r,i)=>{if(updates.has(r.id)){r.detection=updates.get(r.id);const n=$(`[data-detection-index="${i}"]`);if(n)n.innerHTML=detectionIcons(r.detection);}});
    updateDetectionCount();applyRecordingFilters();
   }
  }catch{/* Retry metadata only; never interrupt playback on a transient failure. */}
  scheduleDetectionRefresh(generation,filter);
 },10000);
}
function localInput(date){return new Date(date.getTime()-date.getTimezoneOffset()*60000).toISOString().slice(0,19);}
function resetRecordingResults(){stopRecordingRefresh();clips=[];clipRange=null;$('#player').close();$('#recordingList').innerHTML='<p class="muted">เลือกกล้องและช่วงเวลา แล้วกดค้นหาวิดีโอ</p>';}
function renderRecordings(){
 const to=new Date(),from=new Date(to.getTime()-3600000);stopRecordingRefresh();clips=[];clipRange=null;
 $('#main').innerHTML=title('ดูย้อนหลัง','เลือกกล้อง แล้วกำหนดช่วงเวลาที่ต้องการดู')+`<div class="panel recording-panel"><form id="recordingFilter"><div class="toolbar"><label>กล้อง<select name="camera" required><option value="" disabled selected>เลือกกล้องก่อน</option>${cameras.map(c=>`<option value="${esc(c.id)}">${esc(c.name)}</option>`).join('')}</select></label></div><fieldset id="recordingTimes" disabled hidden class="toolbar"><label>วันเวลาเริ่ม<input name="from" type="datetime-local" step="1" value="${localInput(from)}" required></label><label>วันเวลาสิ้นสุด<input name="to" type="datetime-local" step="1" value="${localInput(to)}" required></label><div class="recording-detection-filters" role="group" aria-label="กรองผลตรวจจับ"><div><label class="check"><input id="filterMotion" type="checkbox"> Motion</label><label class="check"><input id="filterHuman" type="checkbox"> Human</label></div><small class="muted">เลือกทั้งคู่ = พบอย่างใดอย่างหนึ่ง</small></div><button type="button" id="lastHour">1 ชั่วโมงล่าสุด</button><button class="primary" type="submit">ค้นหาวิดีโอ</button></fieldset></form><p id="recordingTimeHint" class="muted" hidden>เวลาตามอุปกรณ์ของคุณ · เริ่มต้นเป็น 1 ชั่วโมงล่าสุด</p><div id="recordingList" hidden></div></div>`;
 const form=$('#recordingFilter');form.elements.camera.onchange=()=>{const selected=!!form.elements.camera.value;$('#recordingTimes').disabled=!selected;$('#recordingTimes').hidden=!selected;$('#recordingTimeHint').hidden=!selected;$('#recordingList').hidden=!selected;resetRecordingResults();};
 for(const id of ['#filterMotion','#filterHuman'])if($(id))$(id).onchange=()=>{stopRecordingExport();applyRecordingFilters();};
 form.elements.from.onchange=form.elements.to.onchange=resetRecordingResults;
 $('#lastHour').onclick=()=>{const end=new Date();form.elements.to.value=localInput(end);form.elements.from.value=localInput(new Date(end.getTime()-3600000));resetRecordingResults();};
 form.onsubmit=e=>{e.preventDefault();loadRecordings().catch(e=>toast(e.message));};
}
async function loadRecordings(){
 const form=$('#recordingFilter');if(!form.reportValidity())return;const f=new FormData(form),from=new Date(f.get('from')),to=new Date(f.get('to'));
 if(!f.get('camera')||!Number.isFinite(+from)||!Number.isFinite(+to)||to<=from){toast('เลือกกล้องและกำหนดเวลาเริ่มก่อนเวลาสิ้นสุด');return;}
 resetRecordingResults();const generation=recordingQuery;$('#recordingList').textContent='กำลังค้นหาวิดีโอ…';const list=[];
 try{
  for(let offset=0;;offset+=1000){const q=new URLSearchParams({camera:f.get('camera'),from:from.toISOString(),to:to.toISOString(),offset});const batch=await api('recording-range?'+q);if(generation!==recordingQuery||page!=='recordings')return;list.push(...batch);if(batch.length<1000)break;$('#recordingList').textContent=`กำลังค้นหา… ${list.length} ไฟล์`;}
  clips=Array.from(new Map(list.map(r=>[r.id,r])).values());clipRange={camera:f.get('camera'),from:+from,to:+to};
  $('#recordingList').innerHTML=clips.length?`<div class="actions recording-summary"><strong id="resultCount">${clips.length} ไฟล์</strong><button id="playAll" class="primary">▶ เล่นทั้งหมด</button><button id="exportRecordings" type="button">ดาวน์โหลดทั้งหมด (.mkv)</button><button id="cancelRecordingExport" type="button" hidden>ยกเลิกการเตรียมไฟล์</button><a id="downloadRecordingExport" class="recording-export-link" download hidden>ดาวน์โหลด MKV</a><small id="recordingExportStatus" class="muted" role="status" aria-live="polite"></small><small class="muted">รวมไฟล์เต็มที่ตรงผลค้นหาและตัวกรองตามลำดับเวลา · คลิปต้น/ท้ายอาจคร่อมช่วงเวลาที่เลือก</small><small id="detectionCount" class="muted" aria-live="polite"></small><small class="muted">Motion / Human · ✓ พบ · − ไม่พบ · ? รอตรวจ/ข้อมูลไม่ครบ</small></div><div class="recording-results">${clips.map((r,i)=>`<div class="recording-row" data-recording-index="${i}"><div class="recording-stamp"><strong>${esc(new Date(r.start).toLocaleTimeString('th-TH',{hour12:false}))}</strong><small>${esc(new Date(r.start).toLocaleDateString('th-TH'))} · ${Math.round(r.duration)}s · ${(r.bytes/1048576).toFixed(1)} MB</small></div><div class="detection-icons" data-detection-index="${i}">${detectionIcons(r.detection)}</div><button data-play="${i}" aria-label="เล่นไฟล์ ${i+1}">▶ เล่น</button><a class="recording-download" href="${recordingDownloadUrl(r)}" download title="ดาวน์โหลดไฟล์ ${i+1}" aria-label="ดาวน์โหลดไฟล์ ${i+1}"><svg viewBox="0 0 24 24" aria-hidden="true"><path d="M12 3v12m-5-5 5 5 5-5M4 16v5h16v-5"/></svg></a></div>`).join('')}</div><p id="noFilteredClips" class="muted" hidden>ไม่พบไฟล์ที่ตรงกับตัวกรอง</p>`:'<div class="empty-card"><h3>ไม่พบไฟล์ในช่วงเวลาที่เลือก</h3><p>ไฟล์จะแสดงหลังบันทึกแต่ละช่วงเสร็จ</p></div>';
  document.querySelectorAll('[data-play]').forEach(b=>b.onclick=()=>{$('#autoNext').checked=false;playClip(Number(b.dataset.play));});
  if($('#playAll'))$('#playAll').onclick=()=>{$('#autoNext').checked=true;playClip(filteredClipIndices()[0]);};
  if($('#exportRecordings'))$('#exportRecordings').onclick=exportRecordings;
  if($('#cancelRecordingExport'))$('#cancelRecordingExport').onclick=()=>{stopRecordingExport();applyRecordingFilters();};
  applyRecordingFilters();updateDetectionCount();scheduleDetectionRefresh(generation,{camera:f.get('camera'),from:from.toISOString(),to:to.toISOString()});
 }catch(e){if(generation===recordingQuery&&page==='recordings')$('#recordingList').textContent='ค้นหาไม่สำเร็จ: '+e.message;}
}
let stopRecordingAudio;
function playClip(index){
 clipIndex=index;const r=clips[index];if(!r)return;clipFinished=false;
 $('#downloadClip').href=recordingDownloadUrl(r);
 $('#playTitle').textContent=r.cameraName;$('#playInfo').textContent=`ไฟล์ ${index+1}/${clips.length} · `+new Date(r.start).toLocaleString('th-TH');
 const video=$('#playVideo');stopRecordingAudio?.();stopRecordingAudio=null;
 if(r.format==='mkv')stopRecordingAudio=startRecordingAudio(video,r.id,()=>toast('เปิดเสียงคลิปไม่ได้'));
 video.onloadedmetadata=()=>{if(clips[clipIndex]?.id!==r.id)return;const offset=Math.max(0,(clipRange.from-new Date(r.start).getTime())/1000);if(offset>0&&offset<video.duration)video.currentTime=offset;video.play().catch(()=>{});};
 video.src=`api/recordings/${r.id}/video`;if(!$('#player').open)$('#player').showModal();video.play().catch(()=>{});
}
function adjacentClip(forward){const indices=filteredClipIndices();const next=forward?indices.find(i=>i>clipIndex):indices.findLast(i=>i<clipIndex);if(next!==undefined)playClip(next);else{$('#playVideo').pause();toast(forward?'เล่นครบช่วงเวลาที่เลือกแล้ว':'ถึงไฟล์แรกแล้ว');}}
function finishClip(){if(clipFinished)return;clipFinished=true;$('#playVideo').pause();if($('#autoNext').checked)adjacentClip(true);}
$('#nextClip').onclick=()=>adjacentClip(true);$('#previousClip').onclick=()=>adjacentClip(false);
$('#playVideo').onended=finishClip;
$('#playVideo').ontimeupdate=()=>{const r=clips[clipIndex];if(r&&clipRange&&$('#player').open&&new Date(r.start).getTime()+$('#playVideo').currentTime*1000>=clipRange.to)finishClip();};
$('#playVideo').onerror=()=>{if($('#player').open){$('#playInfo').textContent+=' · เปิดไฟล์ไม่ได้';toast('เปิดไฟล์นี้ไม่ได้ กรุณาตรวจว่าไฟล์ยังอยู่และไม่เสีย');}};
$('#player').addEventListener('close',()=>{clipFinished=true;stopRecordingAudio?.();stopRecordingAudio=null;const v=$('#playVideo');v.onloadedmetadata=null;v.pause();v.removeAttribute('src');v.load();});

async function renderUsers(){const users=await api('users');$('#main').innerHTML=title('ผู้ใช้งาน','กำหนดสิทธิ์และจัดการบัญชีเข้าเว็บ DVR','<button id="addUser" class="primary">＋ เพิ่มผู้ใช้</button>')+`<div class="panel table-wrap"><table><thead><tr><th>ชื่อผู้ใช้</th><th>สิทธิ์</th><th>สถานะ</th><th></th></tr></thead><tbody>${users.map(u=>`<tr><td>${esc(u.username)} ${u.id===me.id?'<small>(คุณ)</small>':''}</td><td>${roles[u.role]}</td><td>${u.enabled?'เปิดใช้งาน':'ปิดใช้งาน'}</td><td><button data-user="${u.id}">แก้ไข</button></td></tr>`).join('')}</tbody></table></div><p class="note">ผู้ดู: ภาพสด/ย้อนหลัง · ผู้ควบคุม: เพิ่มสิทธิ์ควบคุมกล้อง · ผู้ดูแล: ตั้งค่ากล้อง การบันทึก และบัญชีผู้ใช้<br>เมื่อเปลี่ยนรหัส สิทธิ์ หรือปิดบัญชี เซสชันเดิมของบัญชีนั้นจะหมดอายุ</p>`;$('#addUser').onclick=()=>editUser();document.querySelectorAll('[data-user]').forEach(b=>b.onclick=()=>editUser(users.find(u=>u.id===b.dataset.user)));}
function editUser(user){const u=user||{username:'',role:'viewer',enabled:true};editor(`<div class="dialog-title"><h2>${user?'แก้ไขผู้ใช้':'เพิ่มผู้ใช้'}</h2><button type="button" data-cancel class="quiet">✕</button></div><div class="form-grid"><label>ชื่อผู้ใช้<input name="username" value="${esc(u.username)}" required maxlength="64"></label><label>สิทธิ์<select name="role">${Object.entries(roles).map(([k,v])=>`<option value="${k}" ${u.role===k?'selected':''}>${v}</option>`).join('')}</select></label><label class="wide">${user?'รหัสใหม่ (เว้นว่างเพื่อใช้เดิม)':'รหัสผ่าน'}<input type="password" name="password" autocomplete="new-password" ${user?'':'required'}></label><label class="check"><input name="enabled" type="checkbox" ${u.enabled?'checked':''}> เปิดใช้งาน</label></div><p class="error" role="alert"></p><div class="actions"><button type="button" data-cancel>ยกเลิก</button><button class="primary" type="submit">บันทึก</button></div>`,async f=>{await api('users'+(user?'/'+user.id:''),user?'PUT':'POST',{username:f.get('username'),role:f.get('role'),enabled:f.has('enabled'),password:f.get('password')||null});toast('บันทึกบัญชีแล้ว');if(user?.id===me.id)signedOut();else await renderUsers();});}
$('#accountButton').onclick=()=>editor(`<div class="dialog-title"><h2>เปลี่ยนรหัสผ่านของคุณ</h2><button type="button" data-cancel class="quiet">✕</button></div><div class="form-grid"><label class="wide">รหัสปัจจุบัน<input name="current" type="password" autocomplete="current-password" required></label><label class="wide">รหัสใหม่<input name="newPassword" type="password" autocomplete="new-password" required></label></div><p class="error" role="alert"></p><div class="actions"><button class="primary" type="submit">เปลี่ยนรหัสผ่าน</button></div>`,async f=>{await api('password','POST',{current:f.get('current'),newPassword:f.get('newPassword')});toast('เปลี่ยนรหัสแล้ว กรุณาเข้าสู่ระบบอีกครั้ง');signedOut();});
function watchDetectionStatus(form){
    const panel=form.querySelector('#motionStatus');
    const routes={remote:'MotionService',local:'NAS',paused:'พักตรวจ · เก็บงานไว้ในคิว',unavailable:'ตัวตรวจบน NAS ยังไม่พร้อม'};
    const formatTime=value=>new Date(value).toLocaleString('th-TH');
    let timer, generation=0;
    async function refresh(){
        if(!form.isConnected)return;
        clearTimeout(timer);
        const request=++generation;
        try{
            const {configured,status}=await api('detection-status');
            if(request!==generation || !form.isConnected)return;
            if(!status){
                panel.textContent='รอสถานะจากตัวตรวจ · หากรอนานให้ตรวจสอบบริการตรวจจับ';
            }else{
                const check=status.connection;
                const connection=!configured?'ปิดใช้งาน':check?.ready?'เชื่อมต่อแล้ว':check?.error?'เชื่อมต่อไม่สำเร็จ':'กำลังเชื่อมต่อ';
                const parts=[
                    '<strong>MotionService · '+connection+'</strong>',
                    'งานถัดไป · '+routes[status.route],
                    'กำลังตรวจ · MotionService '+status.remoteJobs+' งาน · NAS '+status.localJobs+' งาน'
                ];
                if(status.remoteCapacity)parts.push('บริการรองรับสูงสุด '+status.remoteCapacity+' งานพร้อมกัน');
                if(check?.error)parts.push('<strong style="color:var(--danger,currentColor)">'+esc(check.error)+'</strong>');
                if(check?.at)parts.push('ตรวจการเชื่อมต่อล่าสุด '+formatTime(check.at));
                if(configured)parts.push(status.lastRemoteSuccess?'MotionService ตรวจสำเร็จล่าสุด '+formatTime(status.lastRemoteSuccess):'ยังไม่มีงานสำเร็จผ่าน MotionService ในรอบนี้');
                panel.innerHTML=parts.join('<br>');
            }
        }catch(error){
            if(request===generation)panel.textContent='อ่านสถานะไม่ได้ · '+error.message;
        }
        if(request===generation && form.isConnected)timer=setTimeout(refresh,4000);
    }
    refresh();
    return refresh;
}
async function renderSystem(){const [sys,audit,detection]=await Promise.all([api('system'),api('audit'),api('detection-settings')]);$('#main').innerHTML=title('ระบบและกิจกรรม','สถานะเซิร์ฟเวอร์และประวัติการเปลี่ยนแปลง')+`<div class="stats"><div class="stat">เซิร์ฟเวอร์ <strong>${esc(sys.machine)}</strong></div><div class="stat">FFmpeg <strong>${sys.ffmpeg?'พร้อม':'ตรวจสอบ path'}</strong></div></div><form id="detectionSettings" class="panel"><h3>ตรวจ Motion / Human</h3><p id="motionStatus" role="status" style="line-height:1.7">กำลังอ่านสถานะ…</p><div class="form-grid"><label>งานพร้อมกันบน NAS<select name="workers">${[1,2,3,4].map(n=>`<option value="${n}" ${detection.workers===n?'selected':''}>${n}</option>`).join('')}</select></label><label>ความเร็วอ่านบน NAS<input name="readRate" type="number" min="0" max="32" step="0.5" value="${detection.readRate}" required><small>เท่าของเวลาวิดีโอ · 0 = ไม่จำกัด</small></label><label>Motion Service URL<input type="url" name="remoteUrl" placeholder="https://server/MotionService" value="${esc(detection.remoteUrl||'')}"><small>เว้นว่างเพื่อใช้ NAS เท่านั้นและลบคีย์</small></label><label>API Key<input name="apiKey" type="password" autocomplete="new-password" minlength="32" maxlength="512"><small>กรอกเมื่อเปลี่ยน URL หรือคีย์เท่านั้น</small></label><label>งานพร้อมกันบน Motion Service<input name="remoteWorkers" type="number" min="1" max="16" required value="${detection.remoteWorkers??1}"></label><label>ลองเชื่อมต่อใหม่ทุก (วินาที)<input name="retrySeconds" type="number" min="1" max="3600" required value="${detection.retrySeconds??15}"></label><label>เมื่อ MotionService ติดต่อไม่ได้<select name="pauseWhenOffline"><option value="false">ตรวจต่อบน NAS</option><option value="true" ${detection.pauseWhenOffline?'selected':''}>พักตรวจและรอเชื่อมต่อใหม่</option></select></label></div><p class="muted">เมื่อพักตรวจ ระบบจะเก็บงานไว้ในคิวและตรวจต่อเมื่อเชื่อมต่อได้ การบันทึกวิดีโอยังทำงานตามปกติ</p><button class="primary" type="submit">บันทึก</button><span id="detectionSettingsStatus" role="status"></span></form><div class="panel"><h3>ข้อมูลแอป</h3><p class="path">${esc(sys.dataRoot)}</p><p class="muted">ไฟล์บัญชีเริ่มต้น: bootstrap.txt · ฐานข้อมูล: dvr.db<br>ข้อมูลกล้องและกุญแจเข้ารหัสอยู่นอกโฟลเดอร์เว็บ</p></div><div class="panel table-wrap activity"><h3>กิจกรรมล่าสุด</h3><table><thead><tr><th>เวลา</th><th>ผู้ใช้</th><th>การกระทำ</th><th>รายละเอียด</th></tr></thead><tbody>${audit.map(a=>`<tr><td>${esc(new Date(a.time).toLocaleString('th-TH'))}</td><td>${esc(a.actor)}</td><td>${esc(a.action)}</td><td>${esc(a.detail)}</td></tr>`).join('')}</tbody></table></div>`;const detectionForm=$('#detectionSettings');const refreshDetection=watchDetectionStatus(detectionForm);detectionForm.onsubmit=async e=>{e.preventDefault();const button=detectionForm.querySelector('button');button.disabled=true;try{const value=Object.fromEntries([...new FormData(detectionForm)].map(([k,v])=>[k,k==='pauseWhenOffline'?v==='true':['remoteUrl','apiKey'].includes(k)?v.trim():Number(v)]));await api('detection-settings','PUT',value);detectionForm.elements.apiKey.value='';refreshDetection();$('#detectionSettingsStatus').textContent='บันทึกแล้ว · ใช้กับงานถัดไป';}catch(err){$('#detectionSettingsStatus').textContent=err.message;}finally{button.disabled=false;}};}
let talk;
function talkClientReason(){if(!isSecureContext)return 'เข้าเว็บผ่าน HTTPS เพื่อใช้ไมโครโฟน';if(androidApp){const version=navigator.userAgent.match(/GimDvrAndroid\/(\d+)\.(\d+)\.(\d+)/),update='พูดผ่านไมโครโฟนต้องใช้แอป Android 1.0.4 ขึ้นไป กรุณาอัปเดต APK ผ่านเว็บ';if(!version)return update;const minimum=[1,0,4];for(let i=0;i<3;i++){const value=Number(version[i+1]);if(value>minimum[i])break;if(value<minimum[i])return update;}}return null;}
function talkDisplay(state,message){const button=$('#talkButton'),status=$('#talkStatus');if(button){button.textContent=state==='talking'?'■ หยุดพูด':state?'ยกเลิกการพูด':'🎙 เริ่มพูดออกลำโพงกล้อง';button.setAttribute('aria-pressed',String(state==='talking'));}if(status)status.textContent=message||({checking:'กำลังตรวจช่องพูดของกล้อง…',permission:'โปรดอนุญาตใช้ไมโครโฟน',connecting:'กำลังเชื่อมต่อช่องพูด…',talking:'กำลังส่งเสียง · กดอีกครั้งเพื่อหยุด'}[state]||'หยุดพูดแล้ว');}
async function toggleTalk(c){if(talk){stopTalk();return;}const reason=talkClientReason();if(reason){talkDisplay(null,reason);return;}
 const next=createCameraTalk({cameraId:c.id,getCapability:()=>api(`cameras/${c.id}/talk-capability`),workletUrl:assetUrl('talk-worklet.js'),onState:state=>{if(talk===next)talkDisplay(state);},onError:message=>{if(talk===next)toast(message);},onEnded:()=>{if(talk===next){talk=null;talkDisplay(null,next.error||'หยุดพูดแล้ว');}}});talk=next;await next.start();
}
function stopTalk(){const previous=talk;talk=null;previous?.stop();talkDisplay(null);}
$('#controls').addEventListener('close',()=>{stopPtz();stopTalk();});window.addEventListener('pagehide',()=>{stopPtz();stopLive();stopTalk();});



let ptzPress=null,controlPosition=null,controlGeneration=0;
function closeFloatingControls(){controlGeneration++;stopPtz();stopTalk();if($('#controls').open)$('#controls').close();}
function positionControls(){const panel=$('#controls');const p=controlPosition||{x:innerWidth-panel.offsetWidth-18,y:110};panel.style.left=Math.max(0,Math.min(p.x,innerWidth-panel.offsetWidth))+'px';panel.style.top=Math.max(0,Math.min(p.y,innerHeight-panel.offsetHeight))+'px';}
function makeControlsDraggable(){const settings=$('#controls details');if(settings)settings.ontoggle=positionControls;const title=$('#controls .dialog-title');title.classList.add('drag-handle');title.title='ลากเพื่อย้ายแผงควบคุม';title.onpointerdown=e=>{if(e.target.closest('button')||e.button!==0)return;e.preventDefault();const panel=$('#controls'),rect=panel.getBoundingClientRect(),dx=e.clientX-rect.left,dy=e.clientY-rect.top;title.setPointerCapture(e.pointerId);title.onpointermove=m=>{controlPosition={x:m.clientX-dx,y:m.clientY-dy};positionControls();};title.onpointerup=title.onpointercancel=()=>{title.onpointermove=null;title.onpointerup=null;title.onpointercancel=null;};};positionControls();}
async function beginPtz(c,direction,button){if(ptzPress)return;const press={camera:c.id,token:crypto.randomUUID(),direction,button,busy:false};ptzPress=press;button.classList.add('pressed');const renew=async()=>{if(ptzPress!==press||press.busy)return;press.busy=true;try{await api(`cameras/${press.camera}/ptz`,'POST',{direction,token:press.token});}catch(e){if(ptzPress===press){$('#controlError').textContent=e.message;stopPtz();}}finally{press.busy=false;}};press.timer=setInterval(renew,180);renew();}
function stopPtz(){const press=ptzPress;ptzPress=null;if(!press)return;clearInterval(press.timer);press.button.classList.remove('pressed');fetch(`api/cameras/${press.camera}/ptz`,{method:'POST',headers:{'Content-Type':'application/json','X-DVR-Request':'1'},body:JSON.stringify({direction:'stop',token:press.token}),keepalive:true}).catch(()=>{});}
function bindPtz(c){document.querySelectorAll('[data-command]').forEach(button=>{const direction=button.dataset.command;if(direction==='stop'){button.onclick=()=>{stopPtz();api(`cameras/${c.id}/ptz`,'POST',{direction:'halt',token:crypto.randomUUID()}).catch(e=>toast(e.message));};return;}button.onpointerdown=e=>{if(e.button!==0)return;e.preventDefault();button.setPointerCapture(e.pointerId);beginPtz(c,direction,button);};button.onpointerup=button.onpointercancel=button.onlostpointercapture=()=>stopPtz();button.onkeydown=e=>{if((e.key===' '||e.key==='Enter')&&!e.repeat){e.preventDefault();beginPtz(c,direction,button);}};button.onkeyup=e=>{if(e.key===' '||e.key==='Enter'){e.preventDefault();stopPtz();}};button.onblur=stopPtz;});}
window.addEventListener('blur',()=>{stopPtz();if(talk?.capturing)stopTalk();});document.addEventListener('visibilitychange',()=>{if(document.hidden){stopPtz();stopTalk();}});window.addEventListener('resize',()=>{if($('#controls').open)positionControls();});
start();


