// node browser-smoke.mjs <built Web directory> <Chrome executable> <output prefix>
// Localhost-only static host; isolated browser profile; no dependencies or external requests.
import http from 'node:http';
import fs from 'node:fs';
import path from 'node:path';
import {spawn} from 'node:child_process';
import {serveTransferFixture} from './smoke-transfer-fixtures.mjs';
const root=path.resolve(process.argv[2]),chromePath=process.argv[3],prefix=path.resolve(process.argv[4]);
if(!fs.existsSync(path.join(root,'index.html')))throw Error('Web build index missing');
const profile=fs.mkdtempSync(path.join(path.dirname(prefix),'svo-browser-profile-'));
const requests=[];
const server=http.createServer((req,res)=>{
 try {
  const name=decodeURIComponent(new URL(req.url,'http://localhost').pathname);
  requests.push('HTTP '+name);
  if(serveTransferFixture(req,res))return;
  const file=path.resolve(root,'.'+(name==='/'?'/index.html':name));
  if(!file.startsWith(root+path.sep)){res.writeHead(403).end();return;}
  const stat=fs.statSync(file);if(!stat.isFile()){res.writeHead(404).end();return;}
  let base=file;
  if(base.endsWith('.br')){res.setHeader('Content-Encoding','br');base=base.slice(0,-3);}
  else if(base.endsWith('.gz')){res.setHeader('Content-Encoding','gzip');base=base.slice(0,-3);}
  const type=base.endsWith('.wasm')?'application/wasm':base.endsWith('.js')?'application/javascript':base.endsWith('.json')?'application/json':base.endsWith('.html')?'text/html':'application/octet-stream';
  res.setHeader('Content-Type',type);res.setHeader('Content-Length',stat.size);
  res.setHeader('Cross-Origin-Opener-Policy','same-origin');res.setHeader('Cross-Origin-Embedder-Policy','require-corp');
  fs.createReadStream(file).pipe(res);
 } catch {res.writeHead(404).end();}
});
await new Promise(resolve=>server.listen(0,'127.0.0.1',resolve));
const port=server.address().port,log=[];
const chrome=spawn(chromePath,['--headless=new','--no-first-run','--disable-background-networking','--disable-extensions','--remote-debugging-address=127.0.0.1','--remote-debugging-port=0','--user-data-dir='+profile,'about:blank'],{stdio:['ignore','ignore','pipe']});
fs.writeFileSync(prefix+'.process.json',JSON.stringify({runnerPid:process.pid,browserPid:chrome.pid,profile}));
let socket;
try {
 const endpoint=await new Promise((resolve,reject)=>{
  const timer=setTimeout(()=>reject(Error('Chrome DevTools startup timed out')),20000);
  chrome.once('error',reject);chrome.once('exit',code=>reject(Error('Chrome exited '+code)));
  chrome.stderr.on('data',b=>{const s=b.toString();log.push(s);const m=s.match(/DevTools listening on (ws:\/\/[^\s]+)/);if(m){clearTimeout(timer);resolve(m[1]);}});
 });
 socket=new WebSocket(endpoint);await new Promise((resolve,reject)=>{socket.onopen=resolve;socket.onerror=reject;});
 let sequence=0,session;const waiting=new Map();
 const send=(method,params={},target=session)=>new Promise((resolve,reject)=>{const id=++sequence;waiting.set(id,{resolve,reject});socket.send(JSON.stringify({id,method,params,...(target?{sessionId:target}:{})}));});
 let finish;
 const result=new Promise((resolve,reject)=>{
  const timer=setTimeout(()=>reject(Error('Web smoke timed out')),Number(process.env.SVO_SMOKE_TIMEOUT_SECONDS??180)*1000);
  finish=text=>{clearTimeout(timer);text.includes('SMOKE_FAIL')?reject(Error(text)):resolve(text);};
 });
 socket.onmessage=event=>{
  const message=JSON.parse(event.data);
  if(message.id){const w=waiting.get(message.id);if(w){waiting.delete(message.id);message.error?w.reject(Error(JSON.stringify(message.error))):w.resolve(message.result);}return;}
  if(message.method==='Fetch.requestPaused'){
   const request=message.params;const url=new URL(request.request.url);
   send(url.hostname==='127.0.0.1'||url.hostname==='localhost'?'Fetch.continueRequest':'Fetch.failRequest',url.hostname==='127.0.0.1'||url.hostname==='localhost'?{requestId:request.requestId}:{requestId:request.requestId,errorReason:'BlockedByClient'},message.sessionId).catch(e=>log.push(String(e)));
  }
  if(message.method==='Runtime.consoleAPICalled'){
   const text=message.params.args.map(a=>a.value??a.description??'').join(' ');log.push(text);
   if(text.includes('SPLAT_COLLISION_SMOKE_PASS')||text.includes('SPLAT_COLLISION_SMOKE_FAIL'))finish(text);
  }
  if(message.method==='Debugger.paused'){log.push('PAUSED_STACK '+JSON.stringify(message.params.callFrames.map(f=>({name:f.functionName,location:f.location,url:f.url}))));}
  if(message.method==='Runtime.exceptionThrown')log.push(JSON.stringify(message.params));
 };
 const target=await send('Target.createTarget',{url:'about:blank'},null);
 session=(await send('Target.attachToTarget',{targetId:target.targetId,flatten:true},null)).sessionId;
 await send('Target.activateTarget',{targetId:target.targetId},null);
 await send('Runtime.enable');await send('Debugger.enable');await send('Page.enable');await send('Page.bringToFront');await send('Fetch.enable',{patterns:[{urlPattern:'http*'}]});
 await send('Page.navigate',{url:'http://127.0.0.1:'+port+'/index.html'+(process.argv.includes('--embedded-only')?'?embedded-only=1':'')});
 let outcome;
 try { outcome=await result; } catch(error) {
  await Promise.race([send('Debugger.pause'),new Promise(resolve=>setTimeout(resolve,2000))]);
  const state=await Promise.race([send('Runtime.evaluate',{expression:'JSON.stringify({focus:document.hasFocus(),visibility:document.visibilityState,canvas:!!document.querySelector("canvas")})',returnByValue:true}),new Promise(resolve=>setTimeout(()=>resolve(null),3000))]);
  log.push('TIMEOUT_STATE '+(state?state.result.value:'renderer did not answer'));throw error;
 }
 const metrics=await send('Runtime.evaluate',{expression:'JSON.stringify({webgpu:!!navigator.gpu,heap:performance.memory?{used:performance.memory.usedJSHeapSize,total:performance.memory.totalJSHeapSize}:null})',returnByValue:true});
 log.push('BROWSER_METRICS '+metrics.result.value);
 const screenshot=await send('Page.captureScreenshot',{format:'png'});fs.writeFileSync(prefix+'.png',Buffer.from(screenshot.data,'base64'));
 console.log(outcome);console.log(log.at(-1));
} finally {
 fs.writeFileSync(prefix+'.log',log.concat(requests).join('\n'));if(socket)socket.close();chrome.kill();server.close();
}
