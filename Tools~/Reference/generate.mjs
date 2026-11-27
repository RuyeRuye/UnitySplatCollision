// Usage: node generate.mjs <local supersplat-viewer repo> <output fixture JSON>
// Runs unmodified pinned upstream TS. Only its PlayCanvas value-math boundary is shimmed.
import fs from 'node:fs';
import path from 'node:path';
import { pathToFileURL, fileURLToPath } from 'node:url';
import { registerHooks, stripTypeScriptTypes } from 'node:module';
import { execFileSync } from 'node:child_process';
const root=path.resolve(process.argv[2]);
const revision=execFileSync('git',['-C',root,'rev-parse','HEAD'],{encoding:'utf8'}).trim();
if(revision!=='453059cefd395e51444188a9909df0b617e3b819')throw Error('Reference revision differs: '+revision);
const shim=new URL('./math-shim.mjs',import.meta.url).href;
registerHooks({
  resolve(specifier,context,next){
    if(specifier==='playcanvas')return {url:shim,shortCircuit:true};
    if(specifier.startsWith('.')&&context.parentURL?.endsWith('.ts')){
      let url=new URL(specifier,context.parentURL);
      if(!path.extname(url.pathname))url=new URL(url.href+'.ts');
      return {url:url.href,shortCircuit:true};
    }
    return next(specifier,context);
  },
  load(url,context,next){
    if(url.endsWith('.ts'))return {format:'module',source:stripTypeScriptTypes(fs.readFileSync(fileURLToPath(url),'utf8'),{mode:'strip'}),shortCircuit:true};
    return next(url,context);
  }
});
const {VoxelCollision}=await import(pathToFileURL(path.join(root,'src/collision/voxel-collision.ts')).href);
const {WalkController}=await import(pathToFileURL(path.join(root,'src/cameras/walk-controller.ts')).href);
const {WalkSource}=await import(pathToFileURL(path.join(root,'src/cameras/walk-source.ts')).href);
const {Vec3}=await import(shim);
const metadata={version:'1.1',gridBounds:{min:[0,0,0],max:[4,4,4]},voxelResolution:.5,leafSize:4,treeDepth:1,nodeCount:9,leafDataCount:16};
const nodes=new Uint32Array(9),leaves=new Uint32Array(16);nodes[0]=0xff000001;
for(let b=0;b<8;b++)nodes[b+1]=b;
for(let z=0;z<8;z++)for(let y=0;y<8;y++)for(let x=0;x<8;x++){
  if(!(y===0||x===7||z===0||y===7))continue;
  const block=(x>>2)|((y>>2)<<1)|((z>>2)<<2),bit=(z&3)*16+(y&3)*4+(x&3);
  leaves[block*2+(bit>>5)]|=(1<<(bit&31));
}
const collision=new VoxelCollision(metadata,nodes,leaves);
const binary=Buffer.alloc((nodes.length+leaves.length)*4);
[...nodes,...leaves].forEach((v,i)=>binary.writeUInt32LE(v>>>0,i*4));
let seed=9173;
const random=()=>{seed=(Math.imul(seed,1664525)+1013904223)>>>0;return seed/4294967296;};
const rays=[],shapes=[];
for(let i=0;i<200;i++){
 const origin=Array.from({length:3},()=>random()*6-1),direction=Array.from({length:3},()=>random()*2-1),len=Math.hypot(...direction);direction.forEach((v,k)=>direction[k]=v/len);
 const exit=i%2===0,hit=collision.queryRay(...origin,...direction,10,exit);
 rays.push({origin,direction,exit,hit:!!hit,point:hit?[hit.x,hit.y,hit.z]:[0,0,0],exitHit:!!hit?.exit});
}
for(let i=0;i<100;i++){
 const center=Array.from({length:3},()=>random()*5-.5),radius=.1+random()*.4,half=i%2===0?0:.55,push={x:0,y:0,z:0};
 const hit=collision.queryCapsule(...center,half,radius,push);
 shapes.push({center,radius,half,hit,push:[push.x,push.y,push.z]});
}
const walk=new WalkController();walk.collision=collision;
const camera={position:new Vec3(2,2,2),angles:new Vec3(0,0,0),distance:1,fov:90};walk.onEnter(camera);
const frames=[];
for(let i=0;i<360;i++){
 const dt=[1/30,1/60,1/144,1/75,.05][i%5],x=i<110?.3:0,z=i<160?1:0,jump=i>=50&&i<80||i>=210&&i<215,yaw=i>=120&&i<150?1.5:0,pitch=i===240?10:0;
 const length=Math.hypot(x,z),scale=length>1?1/length:1;
 const move=[x*scale*4*dt,jump?1:0,z*scale*4*dt];
 walk.update(dt,{read:()=>({move,rotate:[-yaw,-pitch,0]})},camera);
 frames.push({dt,input:[move[0],move[2],jump?1:0,yaw,pitch],eye:[walk._position.x,walk._position.y,walk._position.z],display:[camera.position.x,camera.position.y,camera.position.z],velocity:[walk._velocity.x,walk._velocity.y,walk._velocity.z],yaw:walk._angles.y,pitch:walk._angles.x,grounded:walk._grounded,held:!!walk._pendingCollision});
}
const source=new WalkSource();source.navigateTo(new Vec3(3,2,3));const navigation=[];
for(let i=0;i<40;i++){
 const dt=1/60,position=new Vec3(2+i*.015,2,2+i*.015),angles=new Vec3(0,i*2,0);let move=[0,0,0],rotate=[0,0,0];
 source.update(dt,{position,angles},{deltas:{move:{append:v=>move=v},rotate:{append:v=>rotate=v}}});
 navigation.push({dt,eye:[position.x,position.y,position.z],yaw:angles.y,move:move[2],yawDelta:-rotate[0],active:source.isActive});
}
const fixture={revision,metadataJson:JSON.stringify(metadata),binaryBase64:binary.toString('base64'),rays,shapes,frames,navigation};
fs.writeFileSync(process.argv[3],JSON.stringify(fixture));
console.log(`Upstream fixtures: ${rays.length} rays, ${shapes.length} overlaps, ${frames.length} walk frames, ${navigation.length} navigation frames.`);
