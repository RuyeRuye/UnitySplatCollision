// Local Player smoke with an actual HTTP fault-fixture server. Uses only built-in Node modules.
import http from 'node:http';
import fs from 'node:fs';
import path from 'node:path';
import {spawn} from 'node:child_process';
import {serveTransferFixture} from './smoke-transfer-fixtures.mjs';
const exe=path.resolve(process.argv[2]),prefix=path.resolve(process.argv[3]);
const server=http.createServer((req,res)=>{if(!serveTransferFixture(req,res))res.writeHead(404).end();});
await new Promise(resolve=>server.listen(0,'127.0.0.1',resolve));
const args=['-batchmode','-nographics','-logFile',prefix+'.log','--svo-test-root','http://127.0.0.1:'+server.address().port+'/svo-test/'];
if(process.argv.includes('--embedded-only'))args.push('--svo-embedded-only');
const child=spawn(exe,args,{stdio:'ignore'});
fs.writeFileSync(prefix+'.process.json',JSON.stringify({runnerPid:process.pid,playerPid:child.pid,exe}));
try {
 const code=await new Promise((resolve,reject)=>{
  const timer=setTimeout(()=>{child.kill();reject(Error('Tracked smoke Player timed out'));},180000);
  child.once('error',e=>{clearTimeout(timer);reject(e);});
  child.once('exit',code=>{clearTimeout(timer);resolve(code);});
 });
 console.log(fs.readFileSync(prefix+'.log','utf8').split('\n').filter(l=>l.includes('SVO_')||l.includes('SPLAT_COLLISION_')).join('\n'));
 if(code!==0)throw Error('Player exit '+code);
}finally{server.close();}
