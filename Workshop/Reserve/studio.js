// Copyright 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
"use strict";
(()=>{
const el=id=>document.getElementById(id),rows=JSON.parse(el("catalog").textContent);
const canvas=el("model"),gl=canvas.getContext("webgl2",{alpha:true,antialias:true,preserveDrawingBuffer:true});
const ink=el("joints").getContext("2d");
const wide=n=>Number(n).toLocaleString("en-US"),limit=(x,a,b)=>Math.max(a,Math.min(b,x));
function fail(e){
 el("message").hidden=false;
 el("message").textContent="Could not open this view. "+e.message;
 console.error(e);
}
if(!gl){fail(new Error("Use a browser with WebGL 2 enabled. The separate GLBs also work in a desktop model viewer."));return}
const vertex=`#version 300 es
precision highp float;
layout(location=0) in vec3 xyz;
layout(location=1) in vec3 n;
layout(location=2) in vec2 tex;
layout(location=3) in vec4 joints;
layout(location=4) in vec4 weights;
uniform mat4 camera;
uniform highp sampler2D rigmat;
uniform bool skinned;
out vec2 uv;
out vec3 normal;
mat4 bone(float i){
 int j=int(i);
 return mat4(texelFetch(rigmat,ivec2(0,j),0),texelFetch(rigmat,ivec2(1,j),0),
             texelFetch(rigmat,ivec2(2,j),0),texelFetch(rigmat,ivec2(3,j),0));
}
void main(){
 mat4 skin=mat4(1.);
 if(skinned){
  skin=weights.x*bone(joints.x);
  if(weights.y>0.)skin+=weights.y*bone(joints.y);
  if(weights.z>0.)skin+=weights.z*bone(joints.z);
  if(weights.w>0.)skin+=weights.w*bone(joints.w);
 }
 gl_Position=camera*skin*vec4(xyz,1.);
 normal=mat3(skin)*n;
 uv=tex;
}`;
const fragment=`#version 300 es
precision highp float;
in vec2 uv;
in vec3 normal;
uniform vec3 eye;
uniform int mode;
uniform sampler2D albedo;
uniform sampler2D mask[5];
uniform vec3 colours[5];
out vec4 pixel;
void main(){
 vec4 tex=texture(albedo,uv);
 if(tex.a<0.2)discard;
 vec3 n=normalize(normal);
 if(dot(n,eye)<0.) n=-n;
 float a=texture(mask[0],uv).r,b=texture(mask[1],uv).r,c=texture(mask[2],uv).r;
 float d=texture(mask[3],uv).r,e=texture(mask[4],uv).r;
 vec3 rgb=tex.rgb;
 float amount=a+b+c+d+e;
 if(mode==1 && amount>0.002){
  vec3 paint=colours[0]*a+colours[1]*b+colours[2]*c+colours[3]*d+colours[4]*e;
  float shade=dot(tex.rgb,vec3(.32,.54,.14));
  rgb=mix(rgb,paint/amount*(.45+.85*shade+.40*amount),smoothstep(.012,.28,amount));
 }else if(mode==2) rgb=vec3(.57,.575,.55);
 else if(mode==3){
  pixel=vec4(clamp(vec3(a,b,c)*1.7+vec3(1.,.55,.1)*d+vec3(.1,.85,1.)*e+vec3(.06),0.,1.),1.);
  return;
 }
 vec3 key=normalize(vec3(-.58,.85,.43)+.42*eye);
 float light=.47+.48*max(dot(n,key),0.)+.24*max(dot(n,eye),0.)+.12*n.y;
 float rim=pow(1.-clamp(dot(n,eye),0.,1.),3.);
 float spec=pow(max(dot(n,normalize(eye+key)),0.),33.);
 vec3 colour=pow(max(rgb,vec3(0.)),vec3(.81))*light*1.025;
 colour+=vec3(.32,.47,.55)*rim*(.36+.34*n.y)+vec3(.14)*spec;
 if(mode==1)colour+=colours[4]*e*.26;
 pixel=vec4(clamp(colour,0.,1.),1.);
}`;
function shader(type,source){
 const item=gl.createShader(type);
 gl.shaderSource(item,source);gl.compileShader(item);
 if(!gl.getShaderParameter(item,gl.COMPILE_STATUS))throw Error(gl.getShaderInfoLog(item));
 return item;
}
const program=gl.createProgram();
function prepare(){
 gl.attachShader(program,shader(gl.VERTEX_SHADER,vertex));
 gl.attachShader(program,shader(gl.FRAGMENT_SHADER,fragment));
 gl.linkProgram(program);
 if(!gl.getProgramParameter(program,gl.LINK_STATUS))throw Error(gl.getProgramInfoLog(program));
 gl.useProgram(program);gl.enable(gl.DEPTH_TEST);
 gl.clearColor(0,0,0,0);
 gl.uniform1i(u("rigmat"),6);gl.uniform1i(u("albedo"),0);
 gl.uniform1iv(u("mask[0]"),[1,2,3,4,5]);
 gl.pixelStorei(gl.UNPACK_COLORSPACE_CONVERSION_WEBGL,gl.NONE);
}
const uniforms=new Map();
function u(key){
 if(!uniforms.has(key))uniforms.set(key,gl.getUniformLocation(program,key));
 return uniforms.get(key)
}
try{prepare()}catch(e){fail(e);return}
function bind(slot,texture){
 gl.activeTexture(gl.TEXTURE0+slot);
 gl.bindTexture(gl.TEXTURE_2D,texture);
}
const zero=gl.createTexture();
bind(0,zero);gl.texImage2D(gl.TEXTURE_2D,0,gl.RGBA,1,1,0,gl.RGBA,gl.UNSIGNED_BYTE,new Uint8Array([0,0,0,255]));
gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_MIN_FILTER,gl.NEAREST);
function bytes(key){
 const raw=atob(el(key).textContent),out=new Uint8Array(raw.length);
 for(let j=0;j<raw.length;j++)out[j]=raw.charCodeAt(j);
 return out;
}
async function picture(buffer,grey){
 const data=new Blob([buffer],{type:"image/png"});
 const src=await createImageBitmap(data,{colorSpaceConversion:"none",premultiplyAlpha:"none"});
 const texture=gl.createTexture();bind(0,texture);
 if(grey)gl.texImage2D(gl.TEXTURE_2D,0,gl.R8,gl.RED,gl.UNSIGNED_BYTE,src);
 else gl.texImage2D(gl.TEXTURE_2D,0,gl.RGBA,gl.RGBA,gl.UNSIGNED_BYTE,src);
 gl.generateMipmap(gl.TEXTURE_2D);
 gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_MIN_FILTER,gl.LINEAR_MIPMAP_LINEAR);
 gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_MAG_FILTER,gl.LINEAR);
 src.close();
 return texture;
}
const masks=new Map();
async function open(row){
 const b=bytes(row.file),dv=new DataView(b.buffer);
 const jsonSize=dv.getUint32(12,true),base=28+jsonSize;
 const g=JSON.parse(new TextDecoder().decode(b.subarray(20,20+jsonSize)));
 const arrays=new Map();
 function get(i){
  if(arrays.has(i))return arrays.get(i);
  const a=g.accessors[i],v=g.bufferViews[a.bufferView];
  const T={5123:Uint16Array,5125:Uint32Array,5126:Float32Array}[a.componentType];
  const p=new T(b.buffer,base+(v.byteOffset||0)+(a.byteOffset||0),a.count*({SCALAR:1,VEC2:2,VEC3:3,VEC4:4,MAT4:16}[a.type]));
  arrays.set(i,p);return p;
 }
 const textures=await Promise.all(g.materials.map(async(m,j)=>{
  const pic=g.images[g.textures[m.pbrMetallicRoughness.baseColorTexture.index].source];
  const v=g.bufferViews[pic.bufferView],start=base+(v.byteOffset||0);
  const maps=[picture(b.subarray(start,start+v.byteLength),false)];
  for(let k=0;k<5;k++){
   const key=row.masks[j]?.[k];
   if(key&&!masks.has(key))masks.set(key,picture(bytes(key),true));
   maps.push(key?masks.get(key):zero);
  }
  return Promise.all(maps);
 }));
 const pool=new Map();
 function buffer(target,i){
  if(!pool.has(i)){
   const v=gl.createBuffer();gl.bindBuffer(target,v);
   gl.bufferData(target,get(i),gl.STATIC_DRAW);pool.set(i,v);
  }else gl.bindBuffer(target,pool.get(i));
 }
 const nodes=g.nodes.filter(n=>Number.isInteger(n.mesh)).map(n=>{
  const prim=g.meshes[n.mesh].primitives;
  const items=prim.map(p=>{
   const vao=gl.createVertexArray();gl.bindVertexArray(vao);
   ["POSITION","NORMAL","TEXCOORD_0","JOINTS_0","WEIGHTS_0"].forEach((field,k)=>{
    const i=p.attributes[field];
    if(i===undefined)return;
    buffer(gl.ARRAY_BUFFER,i);
    gl.enableVertexAttribArray(k);gl.vertexAttribPointer(k,[3,3,2,4,4][k],g.accessors[i].componentType,false,0,0);
   });
   buffer(gl.ELEMENT_ARRAY_BUFFER,p.indices);
   gl.bindVertexArray(null);
   return {vao,texture:textures[p.material],indices:get(p.indices),type:g.accessors[p.indices].componentType};
  });
  const a=prim[0].attributes;
  return {slice:n.extras.whmSlice,items,pos:get(a.POSITION),joint:n.skin===0?get(a.JOINTS_0):null,weights:n.skin===0?get(a.WEIGHTS_0):null};
 });
 const clips=g.animations.map(c=>({
  name:c.name,duration:c.extras.duration,frames:c.extras.frames,
  tracks:c.channels.map(ch=>{
   const s=c.samplers[ch.sampler];
   return {id:ch.target.node,rot:ch.target.path==="rotation",keys:get(s.output)};
  })
 }));
 const joints=g.skins[0].joints,inv=get(g.skins[0].inverseBindMatrices);
 const parents=joints.map(()=>-1);
 for(const j of joints)for(const k of g.nodes[j].children||[])if(k<joints.length)parents[k]=j;
 const rig=gl.createTexture();
 bind(6,rig);gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_MIN_FILTER,gl.NEAREST);
 gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_MAG_FILTER,gl.NEAREST);
 gl.texImage2D(gl.TEXTURE_2D,0,gl.RGBA32F,4,joints.length,0,gl.RGBA,gl.FLOAT,null);
 if(gl.getError()!==gl.NO_ERROR)throw Error("Texture or mesh upload failed.");
 return {row,nodes,clips,joints,parents,inv,rig,rest:joints.map(i=>g.nodes[i]),palette:new Float32Array(joints.length*16)};
}
function mul(a,b){
 const result=new Float32Array(16);
 for(let c=0;c<16;c+=4)for(let r=0;r<4;r++)
  result[c+r]=a[r]*b[c]+a[4+r]*b[c+1]+a[8+r]*b[c+2]+a[12+r]*b[c+3];
 return result;
}
function local(p,q){
 const [x,y,z,w]=q;
 return new Float32Array([
  1-2*y*y-2*z*z,2*(x*y+w*z),2*(x*z-w*y),0,
  2*(x*y-w*z),1-2*x*x-2*z*z,2*(y*z+w*x),0,
  2*(x*z+w*y),2*(y*z-w*x),1-2*x*x-2*y*y,0,
  ...p,1]);
}
function pose(a,clip,frame){
 const pos=a.rest.map(n=>n.translation),rot=a.rest.map(n=>n.rotation);
 if(clip)for(const t of clip.tracks){
  const size=t.rot?4:3,offset=frame*size;
  (t.rot?rot:pos)[t.id]=t.keys.subarray(offset,offset+size);
 }
 const world=[];
 function joint(j){
  if(world[j])return world[j];
  const m=local(pos[j],rot[j]),p=a.parents[j];
  return world[j]=p<0?m:mul(joint(p),m);
 }
 for(const j of a.joints)a.palette.set(mul(joint(j),a.inv.subarray(j*16,j*16+16)),j*16);
 a.world=world;
}

let actor=null,clip=null,parts=[],index=0,phase=0,request=0,animating=!matchMedia("(prefers-reduced-motion: reduce)").matches;
let framing=1;
let yaw=.8,pitch=.3,zoom=1,radius=4,center=[0,0,0],showRig=false,spinning=false,dirty=false;
const clampPitch=p=>limit(p,-1.5,1.5);
const unpack=(m,x,y,z,r)=>m[r]*x+m[r+4]*y+m[r+8]*z+m[r+12];
function framePose(){
 const low=[Infinity,Infinity,Infinity],high=[-Infinity,-Infinity,-Infinity];
 const points=[];
 for(const part of parts){
  const {pos,joint,weights}=part;
  for(let i=0;i<pos.length;i+=3){
   const x=pos[i],y=pos[i+1],z=pos[i+2];
   const v=[x,y,z];
   if(joint){
    v.fill(0);
    for(let k=i/3*4;k<i/3*4+4;k++)if(weights[k]>0)
     for(let j=0;j<3;j++)v[j]+=weights[k]*unpack(actor.palette,x,y,z,joint[k]*16+j);
   }
   for(let j=0;j<3;j++){
    low[j]=Math.min(low[j],v[j]);high[j]=Math.max(high[j],v[j]);
   }
   points.push(v);
  }
 }
 center=low.map((a,j)=>(a+high[j])*.5);
 radius=points.reduce((r,v)=>Math.max(r,Math.hypot(v[0]-center[0],v[1]-center[1],v[2]-center[2])),.01);
 if(!Number.isFinite(radius))throw Error("Invalid model extents.");
 zoom=framing=1;
 const m=camera().m;
 let peak=0;
 for(const p of points){
  const d=unpack(m,p[0],p[1],p[2],3);
  peak=Math.max(peak,Math.max(Math.abs(unpack(m,p[0],p[1],p[2],0)),Math.abs(unpack(m,p[0],p[1],p[2],1)))/d);
 }
 framing=limit(.73/Math.max(peak,.2),.82,1.29);
 dirty=true;
}
function camera(){
 const s=Math.sin(yaw),c=Math.cos(yaw),a=Math.sin(pitch),b=Math.cos(pitch);
 const eye=[s*b,a,c*b],right=[c,0,-s],up=[-s*a,b,-c*a];
 const d=-center[0]*eye[0]-center[1]*eye[1]-center[2]*eye[2];
 const x=-center[0]*right[0]-center[1]*right[1]-center[2]*right[2];
 const y=-center[0]*up[0]-center[1]*up[1]-center[2]*up[2];
 const aspect=canvas.width/canvas.height;
 const scale=.83*Math.min(1,aspect)*zoom*framing/radius;
 const sx=scale/aspect,sy=scale,sz=-.05/radius,sw=-.134/radius;
 // Mild perspective. Depth stays fixed when inspecting a small part at higher zoom.
 return {eye,m:new Float32Array([
  sx*right[0],sy*up[0],sz*eye[0],sw*eye[0],
  sx*right[1],sy*up[1],sz*eye[1],sw*eye[1],
  sx*right[2],sy*up[2],sz*eye[2],sw*eye[2],
  sx*x,sy*y,sz*d,1+sw*d])};
}
function overlay(m){
 const w=ink.canvas.width,h=ink.canvas.height;
 ink.clearRect(0,0,w,h);if(!showRig)return;
 const points=actor.world.map(p=>{
  const f=r=>unpack(m,p[12],p[13],p[14],r);
  const d=f(3);
  return [(f(0)/d+1)*w*.5,(1-f(1)/d)*h*.5];
 });
 ink.beginPath();
 actor.parents.forEach((p,i)=>{if(p>=0){ink.moveTo(...points[p]);ink.lineTo(...points[i])}});
 const ratio=canvas.width/canvas.clientWidth;
 ink.strokeStyle="#07121499";ink.lineWidth=3*ratio;ink.stroke();
 ink.strokeStyle="#6ffff5db";ink.lineWidth=1.3*ratio;ink.stroke();
 ink.fillStyle="#fff3bb";
 for(const p of points){ink.beginPath();ink.arc(p[0],p[1],2.3*ratio,0,2*Math.PI);ink.fill()}
}
function redraw(){
 const {m,eye}=camera();
 gl.clear(gl.COLOR_BUFFER_BIT|gl.DEPTH_BUFFER_BIT);
 gl.uniformMatrix4fv(u("camera"),false,m);
 gl.uniform3fv(u("eye"),eye);
 gl.uniform1i(u("mode"),Number(el("mode").value));
 gl.uniform3fv(u("colours[0]"),Array.from(el("paint").querySelectorAll("input")).flatMap(input=>input.value.slice(1).match(/../g).map(x=>parseInt(x,16)/255)));
 bind(6,actor.rig);
 gl.texSubImage2D(gl.TEXTURE_2D,0,0,0,4,actor.joints.length,gl.RGBA,gl.FLOAT,actor.palette);
 let triangles=0;
 for(const node of parts){
  gl.uniform1i(u("skinned"),node.joint?1:0);
  for(const item of node.items){
   gl.bindVertexArray(item.vao);
   for(let slot=0;slot<6;slot++)bind(slot,item.texture[slot]);
   gl.drawElements(gl.TRIANGLES,item.indices.length,item.type,0);
   triangles+=item.indices.length/3;
  }
 }
 gl.bindVertexArray(null);overlay(m);
 el("tri").textContent=wide(triangles);
 el("model").dataset.frame=String(index);
 dirty=false;
}
function size(){
 const density=Math.min(devicePixelRatio||1,2),w=Math.max(2,Math.round(canvas.clientWidth*density)),h=Math.max(2,Math.round(canvas.clientHeight*density));
 if(w!==canvas.width||h!==canvas.height){
  canvas.width=ink.canvas.width=w;canvas.height=ink.canvas.height=h;
  gl.viewport(0,0,w,h);dirty=true;
 }
}
new ResizeObserver(size).observe(canvas);
function seek(i){
 index=limit(i,0,clip.frames-1);
 pose(actor,clip,index);dirty=true;
 el("time").value=index;
 el("number").textContent=(index+1)+" / "+clip.frames;
 el("time").setAttribute("aria-valuetext","Frame "+(index+1)+" of "+clip.frames);
}
function play(v){
 animating=v;
 el("play").textContent=v?"Pause":"Play";
}
function scene(refit=true){
 const allowed=actor.row.looks[el("parts").value];
 parts=actor.nodes.filter(n=>allowed.includes(n.slice));
 if(!parts.length)throw Error("Empty part group");
 if(refit)framePose();
 dirty=true;
}
function choose(){
 clip=actor.clips.find(x=>x.name===el("clip").value);
 phase=0;
 el("time").max=clip.frames-1;
 el("duration").textContent=clip.duration.toFixed(2)+" s";
 el("state").textContent=actor.row.external.includes(clip.name)?"Falcon transfer":"Local track";
 seek(0);
}
function option(sel,name,key=name){
 const it=document.createElement("option");it.value=key;it.textContent=name;sel.append(it);
}
function defaults(){
 const shade=actor.row.faction==="Eldar"?
 ["#248c87","#e5dcc0","#e8a855","#606b72","#ff7346"]:
 ["#dfc598","#723d87","#cf625b","#962943","#ffbe51"];
 for(const [i,input] of [...el("paint").querySelectorAll("input")].entries())input.value=shade[i];
 dirty=true;
}
function reset(){
 yaw=actor.row.yaw;pitch=actor.row.pitch;spinning=false;
 el("spin").setAttribute("aria-pressed","false");framePose();
}
const cache=new Map();
async function select(n){
 const row=rows[n],token=++request;
 el("message").textContent="Opening "+row.name+"…";
 el("message").hidden=false;
 el("stage").dataset.ready="";
 if(!cache.has(n))cache.set(n,open(row));
 const next=await cache.get(n);
 if(token!==request)return;
 actor=next;
 document.documentElement.style.setProperty("--tint",row.faction==="Eldar"?"#96dfd1":"#e4b9e7");
 el("identity").textContent="0"+(n+1)+" / "+row.name;
 el("name").textContent=row.name;
 el("faction").textContent=row.faction;
 el("takes").textContent=row.counts[0];
 el("frames").textContent=wide(row.counts[2]);
 el("bones").textContent=wide(row.skeleton);
 el("note").textContent=row.note;
 el("context").textContent=row.counts[4]+" texture files · "+row.markers+" markers"+(row.counts[1]?" · "+row.counts[1]+" visibility tracks kept separately":"");
 [...el("units").children].forEach((x,i)=>x.setAttribute("aria-pressed",i===n?"true":"false"));
 el("clip").replaceChildren();el("parts").replaceChildren();
 for(const c of actor.clips)option(el("clip"),c.name);
 for(const k of Object.keys(row.looks))option(el("parts"),k);
 el("clip").value=row.clip;
 defaults();choose();scene(false);size();reset();redraw();
 if(gl.getError()!==gl.NO_ERROR)throw Error("The graphics driver rejected a draw call.");
 el("message").hidden=true;
 el("stage").dataset.ready=row.id;
 document.title=row.name+" · AI Apocalypse reserve";
}

rows.forEach((r,n)=>{
 const key=document.createElement("button");
 key.innerHTML='<span class="number">0'+(n+1)+'</span><span><small>'+r.faction+'</small><strong>'+r.name+'</strong></span>';
 key.onclick=()=>select(n).catch(fail);el("units").append(key);
});
for(const name of ["Main","Second","Trim","Weapon","Eyes"]){
 const label=document.createElement("label"),text=document.createElement("span"),input=document.createElement("input");
 text.textContent=name;input.type="color";input.oninput=()=>{dirty=true};
 label.append(text,input);el("paint").append(label);
}
function step(delta){
 if(!actor)return;
 play(false);seek((index+delta+clip.frames)%clip.frames);
 phase=clip.duration*index/Math.max(1,clip.frames-1);
}
el("clip").onchange=()=>{if(actor){choose();framePose()}};
el("parts").onchange=()=>{if(actor)scene()};
el("mode").onchange=()=>{
 el("paint").hidden=el("mode").value!=="1";
 el("restore").disabled=el("paint").hidden;dirty=true;
};
el("time").oninput=()=>{if(actor){index=Number(el("time").value);step(0)}};
el("play").onclick=()=>play(!animating);
el("prev").onclick=()=>step(-1);
el("next").onclick=()=>step(1);
el("reset").onclick=()=>{if(actor)reset()};
el("fit").onclick=()=>{if(actor)framePose()};
el("restore").onclick=()=>{if(actor)defaults()};
el("rig").onclick=()=>{showRig=!showRig;el("rig").setAttribute("aria-pressed",String(showRig));dirty=true};
el("spin").onclick=()=>{spinning=!spinning;el("spin").setAttribute("aria-pressed",String(spinning))};
const pointers=new Map();
function separation(){
 const [[a,b],[c,d]]=[...pointers.values()];return Math.max(1,Math.hypot(a-c,b-d));
}
canvas.onpointerdown=e=>{
 canvas.setPointerCapture(e.pointerId);pointers.set(e.pointerId,[e.clientX,e.clientY]);
 if(spinning)el("spin").click();
};
canvas.onpointermove=e=>{
 if(!pointers.has(e.pointerId))return;
 const [x,y]=pointers.get(e.pointerId);
 const before=pointers.size===2?separation():0;
 pointers.set(e.pointerId,[e.clientX,e.clientY]);
 if(before)zoom=limit(zoom*separation()/before,.25,5);
 else{
  yaw-=(e.clientX-x)*.012;
  pitch=clampPitch(pitch+(e.clientY-y)*.01);
 }
 dirty=true;
};
canvas.onpointercancel=canvas.onlostpointercapture=canvas.onpointerup=e=>pointers.delete(e.pointerId);
canvas.addEventListener("wheel",e=>{e.preventDefault();zoom=limit(zoom*Math.exp(-.0014*e.deltaY),.25,5);dirty=true},{passive:false});
canvas.ondblclick=()=>{if(actor)framePose()};
window.addEventListener("keydown",e=>{
 if(!actor||e.target.matches("button,select,input,summary")||e.ctrlKey||e.metaKey||e.altKey)return;
 switch(e.code){
  case "Space":play(!animating);break;
  case "ArrowLeft":yaw-=.13;break;
  case "ArrowRight":yaw+=.13;break;
  case "ArrowUp":pitch=clampPitch(pitch+.1);break;
  case "ArrowDown":pitch=clampPitch(pitch-.1);break;
  case "Equal":zoom=limit(zoom*1.15,.25,5);break;
  case "Minus":zoom=limit(zoom/1.15,.25,5);break;
  case "KeyF":framePose();break;
  case "Comma":step(-1);break;
  case "Period":step(1);break;
  default:return;
 }
 e.preventDefault();dirty=true;
});
canvas.addEventListener("webglcontextlost",()=>fail(Error("Graphics context lost. Reload this local file to resume.")));
let last=0;
function tick(now){
 const dt=limit((now-last)*.001,0,.13);last=now;
 if(actor&&el("message").hidden){
  if(spinning){yaw+=dt*.26;dirty=true}
  if(animating&&clip.duration>0){
   phase=(phase+dt*Number(el("speed").value))%clip.duration;
   const i=Math.round((clip.frames-1)*phase/clip.duration);
   if(index!==i)seek(i);
  }
  if(dirty)redraw();
 }
 requestAnimationFrame(tick);
}
play(animating);select(0).catch(fail);requestAnimationFrame(tick);
})();
