// Copyright 2026 Demeisen. SPDX-License-Identifier: LicenseRef-Demeisen-AIA-NoClaude-1.0
"use strict";
(()=>{
const el=id=>document.getElementById(id),meta=JSON.parse(el("metadata").textContent);
const canvas=el("craft"),gl=canvas.getContext("webgl2",{antialias:true,alpha:true,preserveDrawingBuffer:true});
let mesh=1,version=1,selected=0,original=false,serial=0,orbit=false;
let yaw=-.92,pitch=.44,zoom=1,dirty=true,current=null,albedo=null;
const planes=[],sources=[],cache=new Map();
function fail(e){el("alert").hidden=false;el("alert").textContent=e.message;el("status").textContent="Check failed";el("proof").classList.add("bad");console.error(e)}
const fromBlob=id=>{
 const str=atob(el(id).textContent),raw=new Uint8Array(str.length);
 for(let i=0;i<raw.length;i++)raw[i]=str.charCodeAt(i);
 return raw;
};
async function sha(data){
 const s=await crypto.subtle.digest("SHA-256",data);
 return [...new Uint8Array(s)].map(x=>x.toString(16).padStart(2,"0")).join("");
}
const vert=`#version 300 es
precision highp float;
layout(location=0)in vec3 pos;
layout(location=1)in vec3 norm;
layout(location=2)in vec2 uv;
uniform mat4 matrix;
out vec2 st;
out vec3 normal;
void main(){
 gl_Position=matrix*vec4(pos,1.);
 st=vec2(uv.x,1.-uv.y);
 normal=norm;
}`;
const frag=`#version 300 es
precision highp float;
uniform vec3 view;
uniform sampler2D paint;
in vec2 st;
in vec3 normal;
out vec4 rgba;
void main(){
 vec3 n=normalize(normal);
 if(dot(n,view)<0.)n=-n;
 vec3 albedo=texture(paint,st).rgb;
 vec3 l=normalize(vec3(-.7,1.,.33)+.27*view);
 float rim=pow(1.-clamp(dot(n,view),0.,1.),3.);
 float spec=pow(max(0.,dot(n,normalize(view+l))),27.);
 float light=.45+.53*max(dot(n,l),0.)+.25*max(dot(n,view),0.)+.12*n.y;
 vec3 reflected=pow(albedo,vec3(.88))*light*1.17;
 vec3 detail=vec3(.27,.32,.37)*rim*(.5+.32*n.y)+vec3(.11,.105,.098)*spec;
 vec3 surface=reflected+detail;
 // Roll off highlights in the inspection light without changing the paint map.
 vec3 hot=max(surface-.56,vec3(0.));
 rgba=vec4(min(surface,vec3(.56))+hot/(1.+hot/.54),1.);
}`;
function shader(kind,code){
 const s=gl.createShader(kind);gl.shaderSource(s,code);gl.compileShader(s);
 if(!gl.getShaderParameter(s,gl.COMPILE_STATUS))throw Error(gl.getShaderInfoLog(s));
 return s;
}
let program;
function init(){
 if(!gl)throw Error("A WebGL 2 browser is required.");
 if(!window.crypto?.subtle||!window.DecompressionStream)throw Error("Open the downloaded file in a current local browser with integrity checks enabled.");
 program=gl.createProgram();
 gl.attachShader(program,shader(gl.VERTEX_SHADER,vert));gl.attachShader(program,shader(gl.FRAGMENT_SHADER,frag));
 gl.linkProgram(program);
 if(!gl.getProgramParameter(program,gl.LINK_STATUS))throw Error(gl.getProgramInfoLog(program));
 gl.useProgram(program);gl.enable(gl.DEPTH_TEST);gl.pixelStorei(gl.UNPACK_COLORSPACE_CONVERSION_WEBGL,gl.NONE);
 gl.uniform1i(gl.getUniformLocation(program,"paint"),0);
}
async function model(i){
 const compressed=fromBlob("mesh"+i);
 const data=await new Response(new Blob([compressed]).stream().pipeThrough(new DecompressionStream("deflate"))).arrayBuffer();
 if(await sha(data)!==meta.mesh.variants[i].surface)throw Error("Mesh checksum mismatch.");
 const vao=gl.createVertexArray();
 gl.bindVertexArray(vao);
 const size=meta.mesh.vertices*32;
 gl.bindBuffer(gl.ARRAY_BUFFER,gl.createBuffer());gl.bufferData(gl.ARRAY_BUFFER,new Uint8Array(data,0,size),gl.STATIC_DRAW);
 for(let k=0;k<3;k++){
  gl.enableVertexAttribArray(k);gl.vertexAttribPointer(k,[3,3,2][k],gl.FLOAT,false,32,k*12);
 }
 gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER,gl.createBuffer());gl.bufferData(gl.ELEMENT_ARRAY_BUFFER,new Uint32Array(data,size),gl.STATIC_DRAW);
 const xyz=new Float32Array(data,0,size/4);
 const lo=[Infinity,Infinity,Infinity],hi=[-Infinity,-Infinity,-Infinity];
 for(let v=0;v<xyz.length;v+=8)for(let j=0;j<3;j++){
  lo[j]=Math.min(lo[j],xyz[v+j]);hi[j]=Math.max(hi[j],xyz[v+j]);
 }
 const center=hi.map((x,j)=>(x+lo[j])*.5);
 return {vao,center,xyz};
}
async function map(i){
 const raw=fromBlob("map"+i);
 if(await sha(raw)!==meta.source[104+i])throw Error("Original file checksum mismatch.");
 const image=await createImageBitmap(new Blob([raw],{type:"image/png"}),{colorSpaceConversion:"none",premultiplyAlpha:"none"});
 if(image.width!==1024||image.height!==1024)throw Error("Unexpected map size.");
 const fbo=gl.createFramebuffer(),texture=gl.createTexture();
 gl.bindTexture(gl.TEXTURE_2D,texture);
 gl.texImage2D(gl.TEXTURE_2D,0,gl.RGBA,gl.RGBA,gl.UNSIGNED_BYTE,image);
 gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_MIN_FILTER,gl.NEAREST);
 gl.bindFramebuffer(gl.FRAMEBUFFER,fbo);
 gl.framebufferTexture2D(gl.FRAMEBUFFER,gl.COLOR_ATTACHMENT0,gl.TEXTURE_2D,texture,0);
 if(gl.checkFramebufferStatus(gl.FRAMEBUFFER)!==gl.FRAMEBUFFER_COMPLETE)throw Error("Texture readback failed.");
 const bytes=new Uint8Array(4*1024*1024);
 gl.readPixels(0,0,1024,1024,gl.RGBA,gl.UNSIGNED_BYTE,bytes);
 gl.bindFramebuffer(gl.FRAMEBUFFER,null);gl.deleteFramebuffer(fbo);gl.deleteTexture(texture);image.close();
 return bytes;
}
function shade(palette,channel,l,b){return Math.min(255,Math.floor((((palette>>channel)&255)*l+(b>>1))/b))}
function transfer(base,dyes){
 const copy=base.slice();let count=0;
 for(let i=0;i<base.length;i+=4){
  const r=base[i],g=base[i+1],b=base[i+2];
  let light,value,dye;
  if(r>=56&&r>g&&g*10>=r*6&&g*10<r*10&&g>b*1.5&&b*2<r){
   light=r;dye=dyes[2];value=208;
  }else{
   const hi=Math.max(r,g,b),lo=Math.min(r,g,b);
   if(lo<12||hi>84||hi-lo>12)continue;
   light=(r*54+g*183+b*19+128)>>8;
   if(light<18||light>72)continue;
   dye=dyes[r>b+3?1:0];value=42;
  }
  copy[i]=shade(dye,16,light,value);copy[i+1]=shade(dye,8,light,value);copy[i+2]=shade(dye,0,light,value);
  if(copy[i]!==r||copy[i+1]!==g||copy[i+2]!==b)count++;
 }
 return {copy,count};
}
async function make(v,who){
 const data=sources[v],item=meta.profiles[who];
 let raw=data,count=0;
 if(item){
  const result=transfer(data,item.values),proof=item.cases[v];
  count=result.count;raw=result.copy;
  const digest=await sha(raw);
  if(proof.changed!==count||proof.alphaChanged||proof.sha256!==digest)
   throw Error("The browser texture differs from the C# result. Reload the original copy.");
 }
 const texture=gl.createTexture();
 gl.bindTexture(gl.TEXTURE_2D,texture);
 gl.texImage2D(gl.TEXTURE_2D,0,gl.RGBA,1024,1024,0,gl.RGBA,gl.UNSIGNED_BYTE,raw);
 gl.generateMipmap(gl.TEXTURE_2D);
 gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_MIN_FILTER,gl.LINEAR_MIPMAP_LINEAR);
 gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_MAG_FILTER,gl.LINEAR);
 return {texture,count};
}
async function show(){
 const ticket=++serial;
 el("stage").dataset.ready="";
 const v=version,who=original?-1:selected,item=meta.profiles[who],key=v+":"+who;
 if(!sources[v]||!planes[mesh])return;
 if(!cache.has(key))cache.set(key,make(v,who));
 const ready=await cache.get(key);
 if(ticket!==serial)return;
 albedo=ready.texture;current=planes[mesh];
 el("name").textContent=item?item.name:"Original converted texture";
 el("joints").textContent=meta.mesh.variants[mesh].joints+" "+(mesh?"joints":"joint")+" · 20,825 triangles";
 el("status").textContent=item?"C# texture matched":"Source file matched";
 el("result").textContent=item?ready.count.toLocaleString("en-US")+" pixels changed with the alpha channel preserved.":"The original converted gunship map before this paint pass.";
 el("source").setAttribute("aria-pressed",String(original));
 el("v104").setAttribute("aria-pressed",String(!version));el("v105").setAttribute("aria-pressed",String(!!version));
 [...el("choices").children].forEach((x,i)=>x.setAttribute("aria-pressed",String(!original&&selected===i)));
 resize();draw();
 if(gl.getError()!==gl.NO_ERROR)throw Error("Graphics error while painting the gunship.");
 el("stage").dataset.ready=[104+v,mesh,item?item.key:"source"].join("-");
}
const limit=(x,a,b)=>Math.max(a,Math.min(x,b));
function resize(){
 const scale=Math.min(devicePixelRatio||1,2);
 const w=Math.max(1,Math.round(canvas.clientWidth*scale)),h=Math.max(1,Math.round(canvas.clientHeight*scale));
 if(canvas.width!==w||canvas.height!==h){canvas.width=w;canvas.height=h;dirty=true}
 gl.viewport(0,0,w,h);
}
function camera(){
 const s=Math.sin(yaw),c=Math.cos(yaw),a=Math.sin(pitch),b=Math.cos(pitch);
 const look=[s*b,a,c*b],right=[c,0,-s],up=[-s*a,b,-c*a];
 const {xyz,center:[cx,cy,cz]}=current;
 const depth=-.015,clip=-.06;
 let left=Infinity,rightmost=-Infinity,top=-Infinity,bot=Infinity;
 for(let i=0;i<xyz.length;i+=8){
  const x=xyz[i]-cx,y=xyz[i+1]-cy,z=xyz[i+2]-cz;
  const w=1+depth*(x*look[0]+y*a+z*look[2]);
  const px=(x*c-z*s)/w,py=(x*up[0]+y*b+z*up[2])/w;
  left=Math.min(left,px);rightmost=Math.max(rightmost,px);bot=Math.min(bot,py);top=Math.max(top,py);
 }
 const aspect=canvas.width/canvas.height;
 const tall=canvas.clientWidth<610;
 const scale=zoom*Math.min(1.8*aspect/(rightmost-left), (tall?1.23:1.38)/(top-bot),.148);
 const tx=-(left+rightmost)*.5*scale/aspect,ty=-(bot+top)*.5*scale-(tall?.13:.059);
 const mat=new Float32Array(16);
 for(let i=0;i<3;i++){
  mat[4*i]=scale*right[i]/aspect+depth*look[i]*tx;
  mat[4*i+1]=scale*up[i]+depth*look[i]*ty;
  mat[4*i+2]=clip*look[i];mat[4*i+3]=depth*look[i];
 }
 for(let r=0;r<4;r++)mat[12+r]=[tx,ty,0,1][r]-mat[r]*cx-mat[4+r]*cy-mat[8+r]*cz;
 return {look,mat};
}
function draw(){
 if(!current||!albedo)return;
 const {look,mat}=camera();
 gl.clear(gl.COLOR_BUFFER_BIT|gl.DEPTH_BUFFER_BIT);
 gl.uniformMatrix4fv(gl.getUniformLocation(program,"matrix"),false,mat);
 gl.uniform3fv(gl.getUniformLocation(program,"view"),look);
 gl.bindVertexArray(current.vao);gl.bindTexture(gl.TEXTURE_2D,albedo);
 gl.drawElements(gl.TRIANGLES,meta.mesh.triangles*3,gl.UNSIGNED_INT,0);
 gl.bindVertexArray(null);dirty=false;
}
let last=0;
function frame(ms){
 if(orbit){yaw+=.00032*Math.min(100,ms-last);dirty=true}
 if(dirty)draw();
 last=ms;requestAnimationFrame(frame);
}
function spin(on){orbit=on;el("orbit").setAttribute("aria-pressed",String(orbit))}
function reset(){yaw=-.92;pitch=.44;zoom=1;spin(false);dirty=true}
function turn(x,y){spin(false);yaw-=x;pitch=limit(pitch+y,-1.53,1.53);dirty=true}
function magnify(k){zoom=limit(zoom*k,.56,3.9);dirty=true}
function repaint(){show().catch(fail)}
function setup(){
 for(const [i,item] of meta.profiles.entries()){
  const btn=document.createElement("button"),strip=document.createElement("span");
  btn.type="button";btn.textContent=item.name;strip.className="chips";strip.setAttribute("aria-hidden","true");
  for(const c of item.values){
   const tile=document.createElement("i"),key="#"+c.toString(16).padStart(6,"0");
   tile.style.backgroundColor=key;tile.title=key;strip.append(tile);
  }
  btn.append(strip);btn.onclick=()=>{selected=i;original=false;repaint()};el("choices").append(btn);
 }
 for(let i=0;i<2;i++)el("v"+(104+i)).onclick=()=>{version=i;repaint()};
 el("mesh").onchange=()=>{mesh=Number(el("mesh").value);repaint()};
 el("source").onclick=()=>{original=!original;repaint()};
 el("orbit").onclick=()=>spin(!orbit);el("reset").onclick=reset;
 let drag=null;
 canvas.onpointerdown=e=>{
  if(!e.isPrimary)return;
  drag=[e.clientX,e.clientY,e.pointerId];canvas.setPointerCapture(e.pointerId);spin(false);
 };
 canvas.onpointermove=e=>{
  if(!drag||drag[2]!==e.pointerId)return;
  turn((e.clientX-drag[0])*.008,(e.clientY-drag[1])*.007);drag=[e.clientX,e.clientY,e.pointerId];
 };
 canvas.onpointerup=canvas.onpointercancel=canvas.onlostpointercapture=e=>{if(drag?.[2]===e.pointerId)drag=null};
 canvas.addEventListener("wheel",e=>{e.preventDefault();magnify(Math.exp(-Math.sign(e.deltaY)*.11))},{passive:false});
 canvas.onkeydown=e=>{
  const cmd={ArrowLeft:()=>turn(-.13,0),ArrowRight:()=>turn(.13,0),ArrowUp:()=>turn(0,.1),ArrowDown:()=>turn(0,-.1),"+":()=>magnify(1.16),"=":()=>magnify(1.16),"-":()=>magnify(.86),"0":reset,Home:reset};
  if(Object.hasOwn(cmd,e.key)){e.preventDefault();cmd[e.key]()}
 };
 new ResizeObserver(resize).observe(canvas);
 canvas.addEventListener("webglcontextlost",()=>fail(Error("Graphics context lost. Reload to restart the viewer.")));
}
async function start(){
 init();
 for(let i=0;i<2;i++){planes[i]=await model(i);sources[i]=await map(i)}
 setup();await show();requestAnimationFrame(frame);
}
start().catch(fail);
})();
