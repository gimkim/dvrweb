'use strict';
let appFullscreenWrap=null;
function liveFullscreenWrap(){return appFullscreenWrap||document.fullscreenElement;}
function unlockLiveOrientation(){try{window.screen?.orientation?.unlock?.();}catch{}}
document.addEventListener('fullscreenchange',()=>{if(!document.fullscreenElement)unlockLiveOrientation();});
window.exitLiveFullscreen=()=>{
 unlockLiveOrientation();
 if(appFullscreenWrap){appFullscreenWrap.classList.remove('app-fullscreen');appFullscreenWrap=null;window.GimDvrAndroid?.setFullscreen(false);window.onLiveFullscreenChanged?.(null);document.dispatchEvent(new Event('gimdvrfullscreenchange'));}
 else if(document.fullscreenElement)document.exitFullscreen().catch(()=>{});
};
function saveLiveFrame(video,wrap){
 if(video.readyState<2||!video.videoWidth||!video.videoHeight)throw Error('ยังไม่มีภาพให้บันทึก');
 const canvas=document.createElement('canvas');canvas.width=video.videoWidth;canvas.height=video.videoHeight;
 const context=canvas.getContext('2d');if(!context)throw Error('อุปกรณ์ไม่รองรับการบันทึกภาพ');
 context.drawImage(video,0,0,canvas.width,canvas.height);
 const link=document.createElement('a');link.href=canvas.toDataURL('image/jpeg',0.95);
 const camera=(video.id||'camera').replace(/^v-/,'').replace(/[^a-zA-Z0-9_-]/g,'_');
 link.download=`GimDVR-${camera}-${new Date().toISOString().replace(/[:.]/g,'-')}.jpg`;
 if(window.GimDvrAndroid){try{if(typeof window.GimDvrAndroid.saveImage!=='function')throw Error('กรุณาอัปเดตแอพ GimDVR เป็น 1.0.2 เพื่อบันทึกภาพ');window.GimDvrAndroid.saveImage(link.href,link.download);}finally{canvas.width=canvas.height=0;}return;}
 link.hidden=true;wrap.appendChild(link);try{link.click();}finally{link.remove();canvas.width=canvas.height=0;}
}
function bindLiveControls(wrap){
 const video=wrap.querySelector('video'),full=wrap.querySelector('[data-live-fullscreen]');let active=true;
 const snapshotRoot=wrap.closest?.('.camera-card')||wrap;
 const snapshots=snapshotRoot.querySelectorAll?Array.from(snapshotRoot.querySelectorAll('[data-live-snapshot]')):[];
 const muters=snapshotRoot.querySelectorAll?Array.from(snapshotRoot.querySelectorAll('[data-live-mute]')):[wrap.querySelector('[data-live-mute]')].filter(Boolean);
 snapshots.forEach(snapshot=>snapshot.onclick=()=>{try{saveLiveFrame(video,wrap);snapshot.title='เซฟภาพปัจจุบัน';}catch(e){snapshot.title=e.message;if(typeof toast==='function')toast(e.message);}});
 video.controls=false;video.disablePictureInPicture=true;video.disableRemotePlayback=true;
 const soundState=()=>{const available=video.dataset?.audioAvailable!=='false',label=available?(video.muted?'เปิดฟังเสียงกล้อง':'ปิดฟังเสียงกล้อง'):'กล้องยังไม่ส่งเสียง';for(const mute of muters){mute.disabled=!available;mute.title=label;mute.setAttribute('aria-label',label);mute.setAttribute('aria-pressed',String(!video.muted&&available));mute.innerHTML=video.muted?'<svg viewBox="0 0 24 24" width="22" height="22" fill="none" stroke="currentColor" stroke-width="2" aria-hidden="true"><path d="M11 5L6 9H3v6h3l5 4zM16 9l6 6m0-6l-6 6"/></svg>':'<svg viewBox="0 0 24 24" width="22" height="22" fill="none" stroke="currentColor" stroke-width="2" aria-hidden="true"><path d="M11 5L6 9H3v6h3l5 4zM15 8a6 6 0 0 1 0 8m3-11a10 10 0 0 1 0 14"/></svg>';}};
 const fullState=()=>{const selected=liveFullscreenWrap()===wrap,label=selected?'ออกจากเต็มจอ':'เต็มจอ';full.title=label;full.setAttribute('aria-label',label);if(document.fullscreenElement===wrap)window.onLiveFullscreenChanged?.(wrap);else if(!liveFullscreenWrap()&&wrap.contains(document.getElementById('controls')))window.onLiveFullscreenChanged?.(null);};
 const contextMenu=e=>e.preventDefault();
 muters.forEach(mute=>mute.onclick=async()=>{if(!active||video.dataset?.audioAvailable==='false')return;video.muted=!video.muted;if(video.dataset)video.dataset.listening=String(!video.muted);soundState();if(!video.muted)try{await video.play();}catch{if(!active)return;video.muted=true;if(video.dataset)video.dataset.listening='false';soundState();if(typeof toast==='function')toast('เบราว์เซอร์ยังไม่อนุญาตเสียง กรุณากดเปิดเสียงอีกครั้ง');}});
 full.disabled=!wrap.requestFullscreen&&!window.GimDvrAndroid;
 full.onclick=async()=>{try{
  if(liveFullscreenWrap()===wrap){window.exitLiveFullscreen();return;}
  if(window.GimDvrAndroid){window.exitLiveFullscreen();appFullscreenWrap=wrap;wrap.classList.add('app-fullscreen');window.GimDvrAndroid.setFullscreen(true);window.onLiveFullscreenChanged?.(wrap);document.dispatchEvent(new Event('gimdvrfullscreenchange'));}
  else{await wrap.requestFullscreen();if(document.fullscreenElement===wrap&&window.matchMedia?.('(pointer:coarse)').matches){try{await window.screen?.orientation?.lock?.('landscape');}catch{full.title='หมุนอุปกรณ์เป็นแนวนอน';}}}
 }catch{full.title='เบราว์เซอร์ไม่อนุญาตให้เปิดเต็มจอ';}};
 video.addEventListener('volumechange',soundState);video.addEventListener('gimdvraudiochange',soundState);video.addEventListener('contextmenu',contextMenu);
 document.addEventListener('fullscreenchange',fullState);document.addEventListener('gimdvrfullscreenchange',fullState);soundState();fullState();
 return {destroy(){active=false;snapshots.forEach(snapshot=>snapshot.onclick=null);if(liveFullscreenWrap()===wrap)window.exitLiveFullscreen();muters.forEach(mute=>mute.onclick=null);full.onclick=null;video.removeEventListener('volumechange',soundState);video.removeEventListener('gimdvraudiochange',soundState);video.removeEventListener('contextmenu',contextMenu);document.removeEventListener('fullscreenchange',fullState);document.removeEventListener('gimdvrfullscreenchange',fullState);}};
}

// Own every capture resource, including a permission prompt that resolves after stop.
function createCameraTalk({cameraId,getCapability,workletUrl,onState=()=>{},onError=()=>{},onEnded=()=>{}}){
 let stopped=false,started=false,ready=false,stream=null,context=null,source=null,processor=null,socket=null,deadline=null;
 let mode='websocket',session=null,createAbort=null,uploadAbort=null,uploading=false,inFlightBytes=0,queueBytes=0,queue=[],flushTimer=null,sequence=0;
 const deleted=new Set(),headers={'X-DVR-Request':'1'};
 const controller={cameraId,error:null,get capturing(){return !!stream;},start,stop};
 function deleteSession(id){if(!/^[a-f0-9]{32}$/.test(id||'')||deleted.has(id))return;deleted.add(id);try{fetch(`api/talk-sessions/${encodeURIComponent(id)}`,{method:'DELETE',headers,credentials:'same-origin',keepalive:true}).catch(()=>{});}catch{}}
 function stop(){if(stopped)return;stopped=true;clearTimeout(deadline);clearTimeout(flushTimer);if(processor){processor.port.onmessage=null;try{processor.disconnect();}catch{}}try{source?.disconnect();}catch{}stream?.getTracks().forEach(track=>track.stop());stream=null;
  // Release the native mic before aborting requests or awaiting any server cleanup.
  createAbort?.abort();uploadAbort?.abort();queue=[];queueBytes=0;if(session){const old=session;session=null;deleteSession(old);}if(socket){socket.onopen=socket.onmessage=socket.onerror=socket.onclose=null;try{socket.close(1000,'Stopped');}catch{}}if(context){try{const result=context.close();result?.catch?.(()=>{});}catch{}}onEnded();
 }
 function fail(error){if(stopped)return;controller.error=error?.message||String(error);onError(controller.error);stop();}
 async function responseError(response,fallback){let value;try{value=await response.json();}catch{}return Error(value?.error||(response.status===401||response.status===403?'ไม่มีสิทธิ์พูด กรุณาเข้าสู่ระบบอีกครั้ง':fallback));}
 async function beginCapture(message){if(stopped||ready)return;if(message.sampleRate!==8000)throw Error('กล้องใช้รูปแบบเสียงที่ยังไม่รองรับ');ready=true;await context.resume();if(stopped)return;source.connect(processor);processor.connect(context.destination);clearTimeout(deadline);const seconds=Number.isFinite(message.maxSeconds)?Math.min(120,Math.max(1,message.maxSeconds)):120;deadline=setTimeout(()=>fail(Error('ครบเวลาพูด กรุณากดเริ่มใหม่')),seconds*1000);onState('talking');}
 function scheduleUpload(){if(stopped||uploading||!ready||!session||!queue.length)return;if(queueBytes>=1600){clearTimeout(flushTimer);flushTimer=null;upload();}else if(flushTimer===null)flushTimer=setTimeout(()=>{flushTimer=null;upload();},100);}
 async function upload(){if(stopped||uploading||!ready||!session||!queue.length)return;clearTimeout(flushTimer);flushTimer=null;uploading=true;
  const count=Math.min(10,queue.length),body=new Uint8Array(count*320);for(let i=0;i<count;i++)body.set(queue.shift(),i*320);queueBytes-=body.byteLength;inFlightBytes=body.byteLength;const id=session,number=sequence++,request=new AbortController();uploadAbort=request;
  try{const response=await fetch(`api/talk-sessions/${encodeURIComponent(id)}`,{method:'PUT',headers:{...headers,'X-DVR-Sequence':String(number),'Content-Type':'application/octet-stream'},credentials:'same-origin',body,signal:request.signal});if(stopped)return;if(response.status!==204)throw await responseError(response,'ส่งเสียงไม่สำเร็จ กรุณาเริ่มใหม่');}
  catch(error){fail(error);}
  finally{if(uploadAbort===request)uploadAbort=null;inFlightBytes=0;uploading=false;if(!stopped)scheduleUpload();}
 }
 function captured(event){if(stopped||!ready)return;const frame=event.data;if(!(frame instanceof ArrayBuffer)||frame.byteLength!==320){fail(Error('รูปแบบเสียงไม่ถูกต้อง'));return;}
  if(mode==='http'){if(queueBytes+inFlightBytes+frame.byteLength>6400){fail(Error('เครือข่ายส่งเสียงไม่ทัน กรุณาลองใหม่'));return;}queue.push(new Uint8Array(frame).slice());queueBytes+=frame.byteLength;scheduleUpload();}
  else{if(socket.readyState!==1)return;if(socket.bufferedAmount+frame.byteLength>6400){fail(Error('เครือข่ายส่งเสียงไม่ทัน กรุณาลองใหม่'));return;}try{socket.send(frame);}catch(error){fail(error);}}
 }
 async function openHttp(){createAbort=new AbortController();const response=await fetch(`api/cameras/${encodeURIComponent(cameraId)}/talk-sessions`,{method:'POST',headers,credentials:'same-origin',signal:createAbort.signal});
  if(!response.ok)throw await responseError(response,'เปิดช่องพูดของกล้องไม่สำเร็จ');const message=await response.json();const id=message.session;
  if(stopped){deleteSession(id);return;}if(!message.ready||!/^[a-f0-9]{32}$/.test(id||'')){deleteSession(id);throw Error(message.error||'ข้อมูลตอบกลับช่องพูดไม่ถูกต้อง');}session=id;await beginCapture(message);
 }
 async function start(){if(started||stopped)return;started=true;
  try{const Audio=window.AudioContext||window.webkitAudioContext;if(Audio){context=new Audio();context.resume()?.catch?.(()=>{});}onState('checking');const capability=await getCapability();if(stopped)return;if(!capability.supported)throw Error(capability.reason||'กล้องยังไม่รองรับการพูด');mode=capability.transport==='http'?'http':'websocket';
   if(!context?.audioWorklet)throw Error('อุปกรณ์นี้ยังไม่รองรับการส่งเสียง');
   if(!navigator.mediaDevices?.getUserMedia)throw Error('อุปกรณ์นี้ยังไม่รองรับไมโครโฟนผ่านเว็บ');onState('permission');
   const capturedStream=await navigator.mediaDevices.getUserMedia({audio:{channelCount:1,echoCancellation:true,noiseSuppression:true,autoGainControl:true}});if(stopped){capturedStream.getTracks().forEach(track=>track.stop());return;}stream=capturedStream;
   await context.audioWorklet.addModule(workletUrl);if(stopped)return;source=context.createMediaStreamSource(stream);processor=new AudioWorkletNode(context,'pcm-capture');processor.port.onmessage=captured;
   onState('connecting');deadline=setTimeout(()=>fail(Error('หมดเวลารอช่องพูดของกล้อง')),40000);
   if(mode==='http'){await openHttp();return;}
   const url=new URL(`api/cameras/${encodeURIComponent(cameraId)}/talk`,location.href);url.protocol=url.protocol==='https:'?'wss:':'ws:';socket=new WebSocket(url.href);socket.binaryType='arraybuffer';
   socket.onmessage=async event=>{if(stopped)return;try{if(typeof event.data!=='string')throw Error('ข้อมูลตอบกลับช่องพูดไม่ถูกต้อง');const message=JSON.parse(event.data);if(message.error)throw Error(message.error);if(message.ready)await beginCapture(message);}catch(error){fail(error);}};
   socket.onerror=()=>fail(Error('เชื่อมต่อช่องพูดไม่สำเร็จ'));socket.onclose=()=>fail(Error('ช่องพูดของกล้องปิดแล้ว'));
  }catch(error){fail(error);}
 }
 return controller;
}
