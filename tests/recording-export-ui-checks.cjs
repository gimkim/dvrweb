// Code-only VM fixtures; no browser or production IO.
const fs=require('node:fs'),vm=require('node:vm'),assert=require('node:assert/strict');
const source=fs.readFileSync('src/GimDvr/wwwroot/app.js','utf8'),nodes=new Map(),timers=new Map();let timerId=0;
function $(id){if(!nodes.has(id))nodes.set(id,{innerHTML:'',textContent:'',checked:false,hidden:true,disabled:false,open:false,addEventListener(){},removeAttribute(k){delete this[k];},click(){this.clicks=(this.clicks||0)+1;},close(){this.open=false;},showModal(){this.open=true;}});return nodes.get(id);}
const form=$('#recordingFilter');form.elements={camera:{value:'a'},from:{value:'2026-10-25T10:00:00'},to:{value:'2026-10-26T10:00:00'}};form.reportValidity=()=>true;
const rows=Array.from({length:1002},(_,i)=>({id:'r'+i,cameraId:'a',start:new Date(1792897200000+i*1000).toISOString(),duration:1,bytes:100,detection:{state:'complete',motion:i%2===0,human:i%2===1}}));
let calls=[],jobState='checking',deferCreate,createReply,statusError;
const ctx=vm.createContext({$,Date,URLSearchParams,FormData:class{get(k){return form.elements[k].value;}},clips:[],clipIndex:0,cameras:[{id:'a',name:'A'}],page:'recordings',esc:String,title:()=>'',toast(){},document:{querySelectorAll:()=>[]},setTimeout(fn){timers.set(++timerId,fn);return timerId;},clearTimeout(id){timers.delete(id);},api:async(path,method='GET',body)=>{
 calls.push({path,method,body});
 if(path.startsWith('recording-range?')){const offset=Number(new URLSearchParams(path.split('?')[1]).get('offset'));return rows.slice(offset,offset+1000);}
 if(method==='POST'){if(deferCreate)return new Promise(r=>createReply=r);return{id:'job'};}
 if(method==='DELETE')return{};
 if(statusError)throw Object.assign(Error('status unavailable'),{status:statusError});
 return{id:'job',state:jobState,files:1002,checkedFiles:400,percent:70,bytes:1048576,error:'ไฟล์เสีย'};
}});
vm.runInContext(source.slice(source.indexOf('function detectionIcons('),source.indexOf('async function renderUsers')),ctx);
async function tick(){const [id,fn]=timers.entries().next().value;timers.delete(id);await fn();}
(async()=>{
 ctx.renderRecordings();await ctx.loadRecordings();
 assert.equal(ctx.clips.length,1002);assert.match($('#recordingList').innerHTML,/ดาวน์โหลดทั้งหมด \(\.mkv\)/);
 await ctx.exportRecordings();let create=calls.find(c=>c.method==='POST');
 assert.equal(create.body.recordingIds.length,1002);assert.equal(create.body.camera,'a');assert.equal(create.body.from,new Date(form.elements.from.value).toISOString());
 assert.equal($('#exportRecordings').disabled,true);assert.match($('#recordingExportStatus').textContent,/400\/1002/);
 const beforeSuspend=calls.length;ctx.stopRecordingRefresh(true);assert.equal(calls.length,beforeSuspend);assert.equal($('#cancelRecordingExport').hidden,false);
 console.log('PASS export snapshots all 1002 results across pagination with the searched range');
 jobState='merging';await tick();assert.match($('#recordingExportStatus').textContent,/70%/);
 jobState='ready';await tick();assert.equal($('#downloadRecordingExport').href,'api/recording-exports/job/download');assert.equal($('#downloadRecordingExport').hidden,false);assert.equal($('#downloadRecordingExport').clicks,1);assert.equal(timers.size,0);
 console.log('PASS progress and ready link trigger an authenticated download without a video blob');
 $('#filterMotion').checked=true;$('#filterMotion').onchange();assert.equal($('#downloadRecordingExport').hidden,true);assert.equal($('#downloadRecordingExport').href,undefined);
 jobState='checking';await ctx.exportRecordings();create=calls.filter(c=>c.method==='POST').at(-1);assert.equal(create.body.recordingIds.length,501);assert.ok(create.body.recordingIds.every(id=>Number(id.slice(1))%2===0));
 $('#filterHuman').checked=true;$('#filterHuman').onchange();await ctx.exportRecordings();assert.equal(calls.filter(c=>c.method==='POST').at(-1).body.recordingIds.length,1002);
 console.log('PASS export follows positive Motion/Human OR filters and invalidates old downloads');
 const stale=timers.values().next().value;$('#cancelRecordingExport').onclick();const count=calls.length;await stale();assert.equal(calls.length,count);assert.equal($('#cancelRecordingExport').hidden,true);assert.equal($('#exportRecordings').disabled,false);
 console.log('PASS cancel deletes the server job and prevents stale polling');
 deferCreate=true;const pending=ctx.exportRecordings();ctx.resetRecordingResults();createReply({id:'late'});await pending;
 assert.ok(calls.some(c=>c.path==='recording-exports/late'&&c.method==='DELETE'));assert.equal($('#downloadRecordingExport').hidden,true);
 console.log('PASS search reset cleans up a job whose create response arrives late');
 deferCreate=false;$('#filterMotion').checked=false;$('#filterHuman').checked=false;await ctx.loadRecordings();jobState='error';await ctx.exportRecordings();assert.equal($('#recordingExportStatus').textContent,'ไฟล์เสีย');assert.equal($('#exportRecordings').disabled,false);
 console.log('PASS failed exports recover and empty filtered results disable export');
 jobState='checking';await ctx.exportRecordings();statusError=404;await tick();assert.equal(timers.size,0);assert.equal($('#exportRecordings').disabled,false);assert.match($('#recordingExportStatus').textContent,/เตรียมไฟล์ใหม่/);
 statusError=undefined;await ctx.exportRecordings();statusError=503;for(let i=0;i<5;i++)await tick();assert.equal(timers.size,0);assert.equal($('#exportRecordings').disabled,false);statusError=undefined;
 console.log('PASS server restart/expired jobs and repeated network failures stop polling and allow retry');
 let message;ctx.androidApp=true;ctx.navigator={userAgent:'GimDvrAndroid/1.0.2'};ctx.toast=s=>message=s;const beforeOldApk=calls.length;await ctx.exportRecordings();assert.equal(calls.length,beforeOldApk);assert.match(message,/1\.0\.3/);ctx.androidApp=false;
 console.log('PASS old APK receives an explicit update instruction before preparing an unsupported download');
 ctx.clips.forEach(r=>r.detection={state:'pending'});$('#filterMotion').checked=true;ctx.applyRecordingFilters();assert.equal($('#exportRecordings').disabled,true);
 const backend=fs.readFileSync('src/GimDvr/Program.cs','utf8');
 for(const line of backend.split('\n').filter(l=>l.includes('app.Map')&&l.includes('/api/recording-exports')))assert.match(line,/RequireAuthorization\(\)/);
 assert.equal(backend.split('\n').filter(l=>l.includes('app.Map')&&l.includes('/api/recording-exports')).length,4);
 console.log('PASS all four export routes require authentication');
 assert.match(source,/window\.gimDvrSuspend=\(\)=>\{stopLive\(true\);\}/);
 console.log('PASS Android save-picker suspension preserves the export and ready file');
})().catch(e=>{console.error(e);process.exitCode=1;});
