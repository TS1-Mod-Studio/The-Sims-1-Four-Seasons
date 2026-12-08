// Reuse the proven passive DirectComposition window, hardware device, flip
// swapchain, timestamp ring and recovery/readback test hooks.
#include "../../Blizzard/gpu/native/blizzard_gpu.cpp"
#include <d2d1_1.h>
#include "../../AllEffectsGpu/effects_gpu.h"
struct Primitive {float x,y,x2,y2,width;UINT color,kind;};
static_assert(sizeof(Primitive)==28);
static const char* weatherShader=R"(
cbuffer Frame:register(b0){float2 viewport;float opacity;float storm;};
Texture2D<float4> particles:register(t0);
Texture2D<float4> background:register(t1);
Texture2D<float4> mask:register(t2);
Texture2D<float4> foreground:register(t3);
Texture2D<float4> lotMask:register(t4);
Texture2D<float4> indoorMask:register(t9);
SamplerState linearClamp:register(s0);
cbuffer World:register(b1){float4 inverseX,inverseY,maskBounds,fogSettings,magic,leafBounds;uint4 config;float4 fogDomain;};
cbuffer IndoorMask:register(b2){float2 indoorOrigin;float2 indoorSize;};
float Outdoor(float2 p){
 float2 q=p-indoorOrigin;
 if(any(q<0)||any(q>=indoorSize))return 1;
 return 1-indoorMask.Load(int3(int2(q),0)).a;
}
float4 PS(float4 pos:SV_POSITION):SV_TARGET {
 int2 p=int2(pos.xy);float4 s=particles.Load(int3(p,0));
 float4 c=background.Load(int3(p,0));
 float2 uv=(pos.xy-maskBounds.xy)/max(maskBounds.zw,1);
 if(magic.z>0&&all(uv>=0)&&all(uv<=1)){float a=magic.z/255*lotMask.SampleLevel(linearClamp,uv,0).r;c=float4(float3(24,34,48)/255*a,a)+c*(1-a);}
 float4 b=float4(float3(12,20,35)/255.0,1)*(18.0/255.0)*storm;
 b=c+b*(1-c.a);b=(s+b*(1-s.a))*mask.Load(int3(p,0)).a*Outdoor(pos.xy);
 return b;
})";
class WeatherRenderer:public Renderer {
public:
 ComPtr<ID2D1Factory1> factory2d;ComPtr<ID2D1Device> device2d;ComPtr<ID2D1DeviceContext> draw;
 ComPtr<ID2D1Bitmap1> drawingTarget;ComPtr<ID2D1SolidColorBrush> brush;
 ComPtr<ID2D1StrokeStyle> round;ComPtr<ID3D11PixelShader> weatherPs;
 Texture background,foreground,flakeAtlas;bool backgroundReady=false,foregroundReady=false;
 EffectsRenderer effects;
 WeatherRenderer():effects(*this){
  Check(D2D1CreateFactory(D2D1_FACTORY_TYPE_SINGLE_THREADED,IID_PPV_ARGS(&factory2d)),"D2D factory");
  ComPtr<IDXGIDevice> dxgi;Check(device.As(&dxgi),"D2D DXGI");Check(factory2d->CreateDevice(dxgi.Get(),&device2d),"D2D hardware device");
  Check(device2d->CreateDeviceContext(D2D1_DEVICE_CONTEXT_OPTIONS_NONE,&draw),"D2D context");
  Check(draw->CreateSolidColorBrush(D2D1::ColorF(1,1,1,1),&brush),"D2D brush");
  auto style=D2D1::StrokeStyleProperties();style.startCap=style.endCap=D2D1_CAP_STYLE_ROUND;
  Check(factory2d->CreateStrokeStyle(style,nullptr,0,&round),"D2D round cap");
  ComPtr<ID3DBlob> blob,error;Check(D3DCompile(weatherShader,strlen(weatherShader),"Weather",nullptr,nullptr,"PS","ps_4_0",D3DCOMPILE_OPTIMIZATION_LEVEL3,0,&blob,&error),"weather composite shader");
  Check(device->CreatePixelShader(blob->GetBufferPointer(),blob->GetBufferSize(),nullptr,&weatherPs),"weather shader");
 }
 void ResizeWeather(int w,int h,int rh){
  if(w==width&&h==height&&rh==rainHeight)return;
  draw->SetTarget(nullptr);drawingTarget.Reset();Resize(w,h,rh);
  ComPtr<IDXGISurface> surface;Check(snow.texture.As(&surface),"D2D target surface");
  auto props=D2D1::BitmapProperties1(D2D1_BITMAP_OPTIONS_TARGET|D2D1_BITMAP_OPTIONS_CANNOT_DRAW,D2D1::PixelFormat(DXGI_FORMAT_B8G8R8A8_UNORM,D2D1_ALPHA_MODE_PREMULTIPLIED),96,96);
  Check(draw->CreateBitmapFromDxgiSurface(surface.Get(),&props,&drawingTarget),"D2D target bitmap");draw->SetTarget(drawingTarget.Get());
  background=MakeTexture(w,h,nullptr,false);foreground=MakeTexture(w,h,nullptr,false);backgroundReady=foregroundReady=false;
 }
 void Frame(const Primitive* primitives,int count,const Sprite* flakes,int flakeCount,const Sprite* stones,int stoneCount,const void* cloud,const void* maskPixels,const void* front,int stride,bool storm,bool present){
  if(injectedLoss){injectedLoss=false;throw Failure{DXGI_ERROR_DEVICE_REMOVED,"injected weather device loss"};}
  if(count<0||count>100000||(!primitives&&count)||(!front&&!foregroundReady)||stride<width*4)throw Failure{E_INVALIDARG,"weather frame"};
  auto& timing=timings[stats.frames%8];bool time=Resolve(timing);if(time){context->Begin(timing.disjoint.Get());context->End(timing.start.Get());}
  ID3D11ShaderResourceView* nulls[10]{};context->PSSetShaderResources(0,10,nulls);context->OMSetRenderTargets(0,nullptr,nullptr);
  if(cloud){context->UpdateSubresource(background.texture.Get(),0,nullptr,cloud,stride,0);backgroundReady=true;}
  if(maskPixels){context->UpdateSubresource(mask.texture.Get(),0,nullptr,maskPixels,stride,0);maskReady=true;stats.maskUploads++;}
  if(!maskReady||!backgroundReady)throw Failure{E_UNEXPECTED,"weather masks missing"};
  if(front){context->UpdateSubresource(foreground.texture.Get(),0,nullptr,front,stride,0);foregroundReady=true;}
  draw->BeginDraw();draw->Clear(D2D1::ColorF(0,0,0,0));draw->SetAntialiasMode(D2D1_ANTIALIAS_MODE_PER_PRIMITIVE);
  // GDI+ uses integer pixel centres; D2D uses half-integer centres.
  draw->SetTransform(D2D1::Matrix3x2F::Translation(.5f,.5f));
  draw->PushAxisAlignedClip(D2D1::RectF(0,0,(float)width,(float)rainHeight),D2D1_ANTIALIAS_MODE_ALIASED);
  for(int i=0;i<count;i++){
   const auto& p=primitives[i];UINT c=p.color;brush->SetColor(D2D1::ColorF(((c>>16)&255)/255.f,((c>>8)&255)/255.f,(c&255)/255.f,(c>>24)/255.f));
   if(p.kind==0)draw->DrawLine(D2D1::Point2F(p.x,p.y),D2D1::Point2F(p.x2,p.y2),brush.Get(),p.width,round.Get());
   else draw->FillEllipse(D2D1::Ellipse(D2D1::Point2F(p.x,p.y),p.x2,p.y2),brush.Get());
  }
  draw->PopAxisAlignedClip();Check(draw->EndDraw(),"D2D precipitation draw");
  if(stoneCount||flakeCount){
   auto rt=snow.rtv.Get();context->OMSetRenderTargets(1,&rt,nullptr);context->IASetInputLayout(layout.Get());context->IASetPrimitiveTopology(D3D11_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
   context->VSSetShader(vs.Get(),nullptr,0);context->PSSetShader(ps.Get(),nullptr,0);context->RSSetState(raster.Get());context->OMSetBlendState(blend.Get(),nullptr,~0u);Setup(width,height,0);
   D3D11_RECT clip{0,0,width,rainHeight};context->RSSetScissorRects(1,&clip);
   if((!stones&&stoneCount)||stoneCount<0||stoneCount>100000)throw Failure{E_INVALIDARG,"weather hail count"};
   if(flakeCount)DrawSprites(flakes,flakeCount,flakeAtlas);
   for(int offset=0;offset<stoneCount;offset+=8800)DrawSprites(stones+offset,std::min(8800,stoneCount-offset),glyphs);
  }
  context->PSSetShaderResources(0,10,nulls);effects.Setup(foreground);auto rt=back.Get();context->OMSetRenderTargets(1,&rt,nullptr);context->OMSetBlendState(nullptr,nullptr,~0u);context->RSSetState(raster.Get());Setup(width,height,storm?1.f:0.f);
  context->IASetInputLayout(nullptr);context->IASetPrimitiveTopology(D3D11_PRIMITIVE_TOPOLOGY_TRIANGLELIST);context->VSSetShader(fullVs.Get(),nullptr,0);context->PSSetShader(weatherPs.Get(),nullptr,0);
  ID3D11ShaderResourceView* resources[]={snow.srv.Get(),background.srv.Get(),mask.srv.Get(),foreground.srv.Get(),effects.LotView()};context->PSSetShaderResources(0,5,resources);context->Draw(6,0);
  context->OMSetBlendState(blend.Get(),nullptr,~0u);effects.Draw(foreground);
  if(time){context->End(timing.end.Get());context->End(timing.disjoint.Get());timing.pending=true;}stats.frames++;
  if(present)Check(swap->Present(0,0),"weather Present");Check(device->GetDeviceRemovedReason(),"weather device health");
 }
};
API int __cdecl WeatherGpuCreate(void** result){if(!result)return(int)E_POINTER;*result=nullptr;return Guard([&]{*result=new WeatherRenderer();});}
API void __cdecl WeatherGpuDestroy(WeatherRenderer* r){delete r;}
API int __cdecl WeatherGpuResize(WeatherRenderer* r,int w,int h,int rh){return Guard([&]{if(!r)throw Failure{E_POINTER,"weather resize"};r->ResizeWeather(w,h,rh);});}
API int __cdecl WeatherGpuSnowAtlas(WeatherRenderer* r,const void* pixels,int w,int h){return Guard([&]{if(!r||!pixels)throw Failure{E_POINTER,"snow atlas"};r->flakeAtlas=r->MakeTexture(w,h,pixels,false);});}
API int __cdecl WeatherGpuRender(WeatherRenderer* r,const Primitive* p,int count,const Sprite* flakes,int fn,const Sprite* s,int n,const void* cloud,const void* mask,const void* foreground,int stride,int storm,int present){return Guard([&]{if(!r)throw Failure{E_POINTER,"weather render"};r->Frame(p,count,flakes,fn,s,n,cloud,mask,foreground,stride,storm!=0,present!=0);});}
API int __cdecl WeatherGpuEffects(WeatherRenderer* r,const Effect* commands,int count,const EffectWorld* world){return Guard([&]{if(!r)throw Failure{E_POINTER,"effects frame"};r->effects.Set(commands,count,world);});}
API int __cdecl WeatherGpuTexture(WeatherRenderer* r,int slot,const void* data,int w,int h){return Guard([&]{if(!r)throw Failure{E_POINTER,"effects upload"};r->effects.Upload(slot,data,w,h);});}
API int __cdecl WeatherGpuTextureRegion(WeatherRenderer* r,int slot,const void* data,int x,int y,int w,int h){return Guard([&]{if(!r)throw Failure{E_POINTER,"effects region upload"};r->effects.UploadRegion(slot,data,x,y,w,h);});}
API int __cdecl WeatherGpuIndoorMask(WeatherRenderer* r,const void* pixels,int w,int h,float x,float y){return Guard([&]{if(!r)throw Failure{E_POINTER,"weather indoor mask"};r->effects.IndoorMask(pixels,w,h,x,y);});}
