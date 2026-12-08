cbuffer Frame:register(b0){float2 viewport;float frameOpacity;float mode;};
cbuffer World:register(b1){
 float4 inverseX,inverseY,maskBounds,fogSettings,magic,leafBounds;
 uint4 config;float4 fogDomain;
};
Texture2D<float4> sceneMask:register(t0);
Texture2D<float4> uiMask:register(t1);
Texture2D<float4> lotMask:register(t2);
Texture2D<float4> roofMask:register(t3);
Texture2D<float4> leafMask:register(t4);
Texture2D<float4> leafDepth:register(t5);
Texture2D<float4> leafAtlas:register(t6);
Texture2D<float4> fogField:register(t7);
Texture2D<float4> front:register(t8);
Texture2D<float4> indoorMask:register(t9);
cbuffer IndoorMask:register(b2){float2 indoorOrigin;float2 indoorSize;};
SamplerState linearClamp:register(s0);
struct Effect {float4 shape:SHAPE;float4 values:VALUES;uint4 flags:FLAGS;float4 extra:EXTRA;};
struct Varying {float4 pos:SV_POSITION;nointerpolation float4 shape:SHAPE;nointerpolation float4 values:VALUES;nointerpolation uint4 flags:FLAGS;nointerpolation float4 extra:EXTRA;};
float2 Corner(uint id){return id==0?float2(0,0):id==1?float2(1,0):id==2?float2(0,1):id==3?float2(0,1):id==4?float2(1,0):float2(1,1);}
float4 Colour(uint c){return float4((c>>16)&255,(c>>8)&255,c&255,c>>24)/255.0;}
float4 Over(float4 above,float4 below){return above+below*(1-above.a);}
float4 Ink(float4 c,float coverage){float a=c.a*saturate(coverage);return float4(c.rgb*a,a);}
Varying VS(Effect e,uint id:SV_VertexID){
 Varying o;float2 lo,hi;uint kind=e.flags.z;
 if(kind==0||kind==4){float pad=kind==4?16*(e.extra.x>0?e.extra.x:1):e.values.x*.5+1;lo=min(e.shape.xy,e.shape.zw)-pad;hi=max(e.shape.xy,e.shape.zw)+pad;}
 else if(kind==1||kind==5){lo=e.shape.xy-e.shape.zw-1;hi=e.shape.xy+e.shape.zw+1;}
 else if(kind==2){lo=min(min(e.shape.xy,e.shape.zw),e.extra.xy)-1;hi=max(max(e.shape.xy,e.shape.zw),e.extra.xy)+1;}
 else {lo=e.shape.xy;hi=e.shape.xy+e.shape.zw;}
 float2 p=lerp(lo,hi,Corner(id));o.pos=float4(p.x/viewport.x*2-1,1-p.y/viewport.y*2,0,1);
 o.shape=e.shape;o.values=e.values;o.flags=e.flags;o.extra=e.extra;return o;
}
float4 FullVS(uint id:SV_VertexID):SV_POSITION{float2 q=Corner(id);return float4(q.x*2-1,1-q.y*2,0,1);}
float Line(float2 p,float2 a,float2 b,float width){float2 d=b-a;float t=dot(p-a,d)/max(dot(d,d),.00001);return saturate(width*.5+.5-length(p-a-saturate(t)*d));}
float Ellipse(float2 p,float2 radius){float r=max(.01,min(radius.x,radius.y));return saturate((1-length(p/max(radius,.01)))*r+.5);}
float Triangle(float2 p,float2 a,float2 b,float2 c){
 float2 ab=b-a,bc=c-b,ca=a-c;float orientation=sign(ab.x*(c-a).y-ab.y*(c-a).x);
 float3 edge=float3(ab.x*(p-a).y-ab.y*(p-a).x,bc.x*(p-b).y-bc.y*(p-b).x,ca.x*(p-c).y-ca.y*(p-c).x)*orientation;
 return saturate(min(min(edge.x/max(length(ab),.001),edge.y/max(length(bc),.001)),edge.z/max(length(ca),.001))+.5);
}
float Lot(float2 p,bool exact){float2 uv=(p-maskBounds.xy)/max(maskBounds.zw,1);if(any(uv<0)||any(uv>=1))return 0;if(exact){uint w,h;lotMask.GetDimensions(w,h);return lotMask.Load(int3(int2(uv*float2(w,h)),0)).a;}return lotMask.SampleLevel(linearClamp,uv,0).r;}
float Outdoor(float2 p){
 float2 q=p-indoorOrigin;
 if(any(q<0)||any(q>=indoorSize))return 1;
 return 1-indoorMask.Load(int3(int2(q),0)).a;
}
float4 PS(Varying i):SV_TARGET{
 float2 p=i.pos.xy-.5;float4 c=Colour(i.flags.x),c2=Colour(i.flags.y),outc=0;uint kind=i.flags.z;
 [branch] if(kind==0)outc=Ink(c,Line(p,i.shape.xy,i.shape.zw,i.values.x));
 else if(kind==1)outc=Ink(c,Ellipse(p-i.shape.xy,i.shape.zw));
 else if(kind==2)outc=Ink(c,Triangle(p,i.shape.xy,i.shape.zw,i.extra.xy));
 else if(kind==3)outc=Ink(lerp(c,c2,saturate((p.y-i.shape.y)/max(1,i.shape.w))),1);
 else if(kind==4){
  float viewScale=i.extra.x>0?i.extra.x:1;
  float2 d=i.shape.xy-i.shape.zw;float t=saturate(dot(p-i.shape.zw,d)/max(dot(d,d),.001));
  float coverage=Line(p,i.shape.xy,i.shape.zw,(i.values.x+5)*viewScale);outc=Ink(float4(c.rgb,18.0/255*c.a),coverage);
  outc=Over(Ink(float4(c.rgb,48.0/255*c.a),Line(p,i.shape.xy,i.shape.zw,(i.values.x+2)*viewScale)),outc);
  outc=Over(Ink(float4(c.rgb,i.values.y/255*c.a*t),Line(p,i.shape.xy,i.shape.zw,i.values.x*viewScale)),outc);
  if(i.values.x>=1.2){
   float pulse=.65+.35*sin(i.values.z+i.values.w*3),r=(3.2+2.8*pulse)*viewScale;float2 q=p-i.shape.xy;
   outc=Over(Ink(float4(c.rgb,110.0/255*pulse*c.a),saturate(1-length(q)/(2*r))),outc);
   float2 a=abs(q);float star=max(Triangle(a,0,float2(0,2.1*r),float2(.25*r,.25*r)),Triangle(a,0,float2(.25*r,.25*r),float2(r,0)));
   outc=Over(Ink(float4(c.rgb,210.0/255*pulse*c.a),star),outc);
   outc=Over(Ink(float4(1,246.0/255,1,245.0/255*c.a),Ellipse(q,viewScale)),outc);
  }
 }
 else if(kind==5){
  float2 q=p-i.shape.xy;float r=i.shape.z;
  [unroll]for(int ring=7;ring>=1;ring--)outc=Over(Ink(float4(c.rgb,c.a*(8-ring)/105.0),Ellipse(q,r*ring/7.0)),outc);
  outc=Over(Ink(c,Ellipse(q,r*.55/7)),outc);
  if(i.values.x>0)outc=Over(Ink(float4(c.rgb,c.a*170/255.0),max(Line(q,float2(-r*.4,0),float2(r*.4,0),1),Line(q,float2(0,-r*.4),float2(0,r*.4),1))),outc);
 }
 else if(kind==6){
  float2 q=p-i.shape.xy-16;int2 source=int2(round(float2(16+(i.extra.y*q.x+i.extra.z*q.y)/i.extra.w,16-i.extra.z*q.x+i.extra.y*q.y)));
  if(any(source<0)||any(source>=32))discard;
  int cell=(int)i.extra.x;outc=leafAtlas.Load(int3(int2(cell%64,cell/64)*32+source,0));
  int2 maskp=int2(p-leafBounds.xy);if(any(maskp<0)||any(maskp>=leafBounds.zw))discard;
  float4 m=leafMask.Load(int3(maskp,0));if((i.values.x>0?m.g:m.r)<.5)discard;
  if(i.values.x==0){uint4 b=(uint4)round(leafDepth.Load(int3(maskp,0))*255);uint bits=b.b|(b.g<<8)|(b.r<<16)|(b.a<<24);if(asfloat(bits)<asfloat(i.flags.x))discard;}
 }
 else if(kind==7){uint w,h;leafAtlas.GetDimensions(w,h);float2 uv=(i.extra.xy+(i.pos.xy-i.shape.xy)/i.shape.zw*i.extra.zw)/float2(w,h);outc=leafAtlas.SampleLevel(linearClamp,uv,0)*i.values.x;}
 float maskValue=uiMask.Load(int3(int2(i.pos.xy),0)).a;
 if(i.flags.w==0||i.flags.w==4)maskValue*=sceneMask.Load(int3(int2(i.pos.xy),0)).a*Outdoor(i.pos.xy);
 if(i.flags.w==1&&config.z!=0)maskValue*=roofMask.Load(int3(int2(i.pos.xy),0)).a;
 if(i.flags.w==2)maskValue*=Lot(p,true);
 return outc*maskValue;
}
float Smooth(float x){return x*x*(3-2*x);}
float Hash(int3 p,uint seed){uint h=(uint)p.x*374761393u+(uint)p.y*668265263u+(uint)p.z*2246822519u+seed*3266489917u;h=(h^(h>>13))*1274126177u;return (h^(h>>16))/4294967295.0;}
float Noise(float3 p,uint seed){int3 b=(int3)floor(p);float3 f=p-b;f=f*f*(3-2*f);return lerp(lerp(lerp(Hash(b,seed),Hash(b+int3(1,0,0),seed),f.x),lerp(Hash(b+int3(0,1,0),seed),Hash(b+int3(1,1,0),seed),f.x),f.y),lerp(lerp(Hash(b+int3(0,0,1),seed),Hash(b+int3(1,0,1),seed),f.x),lerp(Hash(b+int3(0,1,1),seed),Hash(b+1,seed),f.x),f.y),f.z);}
float4 FieldPS(float4 pos:SV_POSITION):SV_TARGET{
 float2 p=fogDomain.xy+fogDomain.zw*pos.xy/config.y;float x=p.x,y=p.y,t=inverseX.w,k=1/(7*fogSettings.x);
 float baseField=Noise(float3(x*k*.42+t*.012,y*k*.42-t*.007,t*.011),11^config.x);
 float banks=Noise(float3(x*k-t*.025,y*k*.8+t*.014,t*.017),37^config.x)*.72+Noise(float3(x*k*2-t*.019,y*k*1.6+t*.01,t*.022),81^config.x)*.28;
 float detail=Noise(float3(x*k*3.8+t*.029,y*k*3.1+t*.017,t*.031),123^config.x);
 float clusters=Smooth(saturate((banks-(.76-fogSettings.y*.53))/.29));float broad=Smooth(saturate((baseField-.58)/.3))*.13;
 float density=(broad+clusters*(.78+detail*.22))*fogSettings.z;
 float development=Smooth(inverseY.w);
 float alpha=floor(saturate(fogSettings.w*(1-exp(-density*1.5))*development)*255)/255;
 float3 colour=1;
 if(magic.x>0){
  float f=Smooth(saturate((Noise(float3(x*.085+t*.006,y*.12-t*.004,t*.009),791)-.35)/.3));
  float energy=pow(Noise(float3(x*.17,y*.17,t*.045),991),6)*.22*magic.y;
  float3 mixed=lerp(float3(161,91,233),float3(55,222,226),f);mixed=lerp(float3(161,91,233),mixed,saturate(development));
  colour=lerp(1,floor(clamp(255+(mixed-255)*(.83+.15*magic.y)+energy*100,0,255))/255,magic.x);
 }
 return float4(colour*alpha,alpha);
}
float4 FogPS(float4 pos:SV_POSITION):SV_TARGET{float2 p=pos.xy;float2 tile=float2(dot(inverseX.xyz,float3(p,1)),dot(inverseY.xyz,float3(p,1)));float2 uv=(tile-fogDomain.xy)/max(fogDomain.zw,1);if(any(uv<0)||any(uv>1))return 0;return fogField.SampleLevel(linearClamp,uv,0)*Lot(p,true)*uiMask.Load(int3(int2(p),0)).a;}
float4 CloudPS(float4 pos:SV_POSITION):SV_TARGET{return Ink(float4(float3(24,34,48)/255,magic.z/255),Lot(pos.xy,false)*sceneMask.Load(int3(int2(pos.xy),0)).a*Outdoor(pos.xy));}
float4 FrontPS(float4 pos:SV_POSITION):SV_TARGET{return front.Load(int3(int2(pos.xy),0));}
