import fs from 'node:fs';
import vm from 'node:vm';
import assert from 'node:assert/strict';
const html=fs.readFileSync(process.argv[2],'utf8');
const start=html.indexOf('    function focusCanvas()'),end=html.indexOf('    const loader =',start);
assert(start>=0&&end>start,'Browse entry handler missing');
for(const fullscreen of [false,true]){
 let handler,afterFullscreen,focus=0,pointer=0,sent=0;
 const entry={hidden:false,style:{}};
 const context={canvas:{focus(){focus++},requestPointerLock(){pointer++}},entry,
  enter:{addEventListener(name,fn){handler=fn}},window:{},
  instance:{SendMessage(go,method){assert.equal(go,'PoiSystem');assert.equal(method,'EnterFromBrowser');sent++},SetFullscreen(){afterFullscreen()}},
  document:{getElementById(){return {checked:fullscreen}},addEventListener(name,fn){afterFullscreen=fn},removeEventListener(){}},setTimeout(){}};
 vm.runInNewContext(html.slice(start,end),context);handler();
 assert.equal(sent,1);assert.equal(focus,1);assert.equal(pointer,0);assert.equal(entry.hidden,true);assert.equal(entry.style.display,'none');
}
console.log('PASS: browser entry and fullscreen focus preserve the free Browse pointer.');
