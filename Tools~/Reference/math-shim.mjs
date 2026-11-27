// Minimal value-math boundary for running the unmodified upstream controllers under Node.
// Not a renderer/engine replacement; the collision and walk algorithms are loaded from upstream.
export class Vec3 {
  constructor(x=0,y=0,z=0){this.x=x;this.y=y;this.z=z;}
  set(x,y,z){this.x=x;this.y=y;this.z=z;return this;}
  copy(v){return this.set(v.x,v.y,v.z);}
  add(v){this.x+=v.x;this.y+=v.y;this.z+=v.z;return this;}
  sub(v){this.x-=v.x;this.y-=v.y;this.z-=v.z;return this;}
  mulScalar(s){this.x*=s;this.y*=s;this.z*=s;return this;}
  lengthSq(){return this.x*this.x+this.y*this.y+this.z*this.z;}
  length(){return Math.sqrt(this.lengthSq());}
  normalize(){const n=this.length();return n?this.mulScalar(1/n):this;}
  lerp(a,b,t){return this.set(a.x+(b.x-a.x)*t,a.y+(b.y-a.y)*t,a.z+(b.z-a.z)*t);}
  clone(){return new Vec3(this.x,this.y,this.z);}
}
Vec3.FORWARD=new Vec3(0,0,-1);Vec3.RIGHT=new Vec3(1,0,0);Vec3.UP=new Vec3(0,1,0);
export class Quat {
  setFromEulerAngles(x,y,z){
    const r=Math.PI/360,sx=Math.sin(x*r),cx=Math.cos(x*r),sy=Math.sin(y*r),cy=Math.cos(y*r),sz=Math.sin(z*r),cz=Math.cos(z*r);
    this.x=sx*cy*cz-cx*sy*sz;this.y=cx*sy*cz+sx*cy*sz;this.z=cx*cy*sz-sx*sy*cz;this.w=cx*cy*cz+sx*sy*sz;return this;
  }
  transformVector(v,out){const x=v.x,y=v.y,z=v.z,qx=this.x,qy=this.y,qz=this.z,qw=this.w;
    const ix=qw*x+qy*z-qz*y,iy=qw*y+qz*x-qx*z,iz=qw*z+qx*y-qy*x,iw=-qx*x-qy*y-qz*z;
    return out.set(ix*qw-iw*qx-iy*qz+iz*qy,iy*qw-iw*qy-iz*qx+ix*qz,iz*qw-iw*qz-ix*qy+iy*qx);
  }
}
export const math={clamp:(v,a,b)=>Math.max(a,Math.min(b,v)),lerp:(a,b,t)=>a+(b-a)*t,lerpAngle:(a,b,t)=>{let d=b-a;if(d>180)b-=360;if(d< -180)b+=360;return a+(b-a)*t;}};
