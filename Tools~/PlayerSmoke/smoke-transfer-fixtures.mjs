// Local test-only responses. Never imported by the production package.
const json=JSON.stringify({version:'1.1',gridBounds:{min:[0,0,0],max:[4,4,4]},voxelResolution:1,leafSize:4,treeDepth:0,nodeCount:1,leafDataCount:2});
const bytes=Buffer.from([0,0,0,0,15,0,15,0,15,0,15,0]);
export function serveTransferFixture(req,res){
 const url=new URL(req.url,'http://localhost');
 if(!url.pathname.startsWith('/svo-test/'))return false;
 const name=url.pathname.slice('/svo-test/'.length);
 let body=name.endsWith('.json')?Buffer.from(json):bytes;
 if(name==='oversize.voxel.json')body=Buffer.alloc(1024*1024+1,32);
 if(url.searchParams.get('case')==='short')body=body.subarray(0,body.length-1);
 if(url.searchParams.get('case')==='trailing')body=Buffer.concat([body,Buffer.from([0])]);
 res.writeHead(200,{'Content-Type':name.endsWith('.json')?'application/json':'application/octet-stream','Content-Length':body.length});
 if(url.searchParams.get('case')==='slow'){
  res.write(body.subarray(0,1));
  const timer=setTimeout(()=>res.end(body.subarray(1)),1500);
  res.on('close',()=>clearTimeout(timer));
 }else res.end(body);
 return true;
}
