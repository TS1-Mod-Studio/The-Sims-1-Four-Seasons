struct Effect {float shape[4],values[4];UINT flags[4];float extra[4];};
struct EffectWorld {float inverseX[4],inverseY[4],maskBounds[4],fogSettings[4],magic[4],leafBounds[4];UINT config[4];float fogDomain[4];};
static_assert(sizeof(Effect)==64&&sizeof(EffectWorld)==128);
class EffectsRenderer {
 Renderer& r;
 ComPtr<ID3D11VertexShader> vs,full;ComPtr<ID3D11PixelShader> ps,fieldPs,fogPs,cloudPs,frontPs;
 ComPtr<ID3D11InputLayout> layout;ComPtr<ID3D11Buffer> instances,constants,indoorConstants;
 Texture textures[7],field;int sizes[7][2]{};int resolution=0;
 Texture indoors;
 float indoorBounds[4]{};
 std::vector<Effect> commands,batch;EffectWorld world{};
 void Full(ID3D11PixelShader* pixelShader){r.context->IASetInputLayout(nullptr);r.context->VSSetShader(full.Get(),nullptr,0);r.context->PSSetShader(pixelShader,nullptr,0);r.context->Draw(6,0);}
 void Resources(Texture& foreground){ID3D11ShaderResourceView* views[]={r.mask.srv.Get(),textures[1].srv.Get(),textures[0].srv.Get(),textures[2].srv.Get(),textures[3].srv.Get(),textures[4].srv.Get(),textures[5].srv.Get(),field.srv.Get(),foreground.srv.Get(),indoors.srv.Get()};r.context->PSSetShaderResources(0,10,views);}
 void Unbind(){ID3D11ShaderResourceView* empty[10]{};r.context->PSSetShaderResources(0,10,empty);r.context->OMSetRenderTargets(0,nullptr,nullptr);}
public:
 EffectsRenderer(Renderer& renderer):r(renderer){
  const char* source=
#include "effects_shader.inc"
  ;
  auto compile=[&](const char* entry,const char* profile){ComPtr<ID3DBlob> b,e;HRESULT hr=D3DCompile(source,strlen(source),"Effects",nullptr,nullptr,entry,profile,D3DCOMPILE_OPTIMIZATION_LEVEL3,0,&b,&e);if(FAILED(hr)&&e)OutputDebugStringA((char*)e->GetBufferPointer());Check(hr,entry);return b;};
  auto v=compile("VS","vs_4_0"),f=compile("FullVS","vs_4_0");Check(r.device->CreateVertexShader(v->GetBufferPointer(),v->GetBufferSize(),nullptr,&vs),"effects VS");Check(r.device->CreateVertexShader(f->GetBufferPointer(),f->GetBufferSize(),nullptr,&full),"effects full VS");
  auto pixel=[&](const char* entry,ComPtr<ID3D11PixelShader>& target){auto b=compile(entry,"ps_4_0");Check(r.device->CreatePixelShader(b->GetBufferPointer(),b->GetBufferSize(),nullptr,&target),entry);};
  pixel("PS",ps);pixel("FieldPS",fieldPs);pixel("FogPS",fogPs);pixel("CloudPS",cloudPs);pixel("FrontPS",frontPs);
  D3D11_INPUT_ELEMENT_DESC d[]={{"SHAPE",0,DXGI_FORMAT_R32G32B32A32_FLOAT,0,0,D3D11_INPUT_PER_INSTANCE_DATA,1},{"VALUES",0,DXGI_FORMAT_R32G32B32A32_FLOAT,0,16,D3D11_INPUT_PER_INSTANCE_DATA,1},{"FLAGS",0,DXGI_FORMAT_R32G32B32A32_UINT,0,32,D3D11_INPUT_PER_INSTANCE_DATA,1},{"EXTRA",0,DXGI_FORMAT_R32G32B32A32_FLOAT,0,48,D3D11_INPUT_PER_INSTANCE_DATA,1}};
  Check(r.device->CreateInputLayout(d,4,v->GetBufferPointer(),v->GetBufferSize(),&layout),"effects layout");
  D3D11_BUFFER_DESC b{};b.ByteWidth=4096*sizeof(Effect);b.Usage=D3D11_USAGE_DYNAMIC;b.BindFlags=D3D11_BIND_VERTEX_BUFFER;b.CPUAccessFlags=D3D11_CPU_ACCESS_WRITE;Check(r.device->CreateBuffer(&b,nullptr,&instances),"effects instances");
  b.ByteWidth=sizeof(EffectWorld);b.BindFlags=D3D11_BIND_CONSTANT_BUFFER;Check(r.device->CreateBuffer(&b,nullptr,&constants),"effects constants");
  b.ByteWidth=sizeof(indoorBounds);Check(r.device->CreateBuffer(&b,nullptr,&indoorConstants),"indoor mask constants");
  UINT white=0xffffffff,zero=0;for(int i=0;i<7;i++)Upload(i,i==1?&white:&zero,1,1);batch.reserve(4096);
 }
 void Upload(int slot,const void* data,int w,int h){
  if(slot<0||slot>=7||!data)throw Failure{E_INVALIDARG,"effect texture"};Unbind();
  if(sizes[slot][0]!=w||sizes[slot][1]!=h){textures[slot]=r.MakeTexture(w,h,data,false);sizes[slot][0]=w;sizes[slot][1]=h;}
  else r.context->UpdateSubresource(textures[slot].texture.Get(),0,nullptr,data,w*4,0);
 }
 void UploadRegion(int slot,const void* data,int x,int y,int w,int h){
  if(slot<0||slot>=7||!data||x<0||y<0||w<=0||h<=0||
     x>sizes[slot][0]-w||y>sizes[slot][1]-h)
   throw Failure{E_INVALIDARG,"effect texture region"};
  Unbind();
  D3D11_BOX box{(UINT)x,(UINT)y,0,(UINT)(x+w),(UINT)(y+h),1};
  r.context->UpdateSubresource(textures[slot].texture.Get(),0,&box,data,w*4,0);
 }
 void Set(const Effect* data,int count,const EffectWorld* value){if(count<0||count>262144||(!data&&count)||!value)throw Failure{E_INVALIDARG,"effects commands"};commands.clear();if(count)commands.assign(data,data+count);world=*value;}
 void IndoorMask(const void* pixels,int w,int h,float x,float y){
  if(pixels){
   Unbind();
   indoors=r.MakeTexture(w,h,pixels,false);
   r.stats.maskUploads++;
  }
  indoorBounds[0]=x;indoorBounds[1]=y;indoorBounds[2]=(float)w;indoorBounds[3]=(float)h;
 }
 ID3D11ShaderResourceView* LotView(){return textures[0].srv.Get();}
 void Setup(Texture& foreground){
  D3D11_MAPPED_SUBRESOURCE m{};Check(r.context->Map(constants.Get(),0,D3D11_MAP_WRITE_DISCARD,0,&m),"map effects world");memcpy(m.pData,&world,sizeof(world));r.context->Unmap(constants.Get(),0);
  auto c=constants.Get();r.context->VSSetConstantBuffers(1,1,&c);r.context->PSSetConstantBuffers(1,1,&c);
  Check(r.context->Map(indoorConstants.Get(),0,D3D11_MAP_WRITE_DISCARD,0,&m),"map indoor mask");
  memcpy(m.pData,indoorBounds,sizeof(indoorBounds));r.context->Unmap(indoorConstants.Get(),0);
  c=indoorConstants.Get();r.context->PSSetConstantBuffers(2,1,&c);
  auto s=r.sampler.Get();r.context->PSSetSamplers(0,1,&s);r.context->IASetPrimitiveTopology(D3D11_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
  if(world.magic[3]>0){
   int n=std::clamp((int)world.config[1],96,256);if(resolution!=n){Unbind();field=r.MakeTexture(n,n,nullptr,true);resolution=n;}
   Unbind();auto rt=field.rtv.Get();r.context->OMSetRenderTargets(1,&rt,nullptr);r.Setup(n,n,0);r.context->OMSetBlendState(nullptr,nullptr,~0u);Full(fieldPs.Get());
  }
  Unbind();auto rt=r.back.Get();r.context->OMSetRenderTargets(1,&rt,nullptr);r.Setup(r.width,r.height,0);r.context->RSSetState(r.raster.Get());r.context->OMSetBlendState(r.blend.Get(),nullptr,~0u);Resources(foreground);
 }
 void Clouds(){if(world.magic[2]>0)Full(cloudPs.Get());}
 void Draw(Texture& foreground){
  Resources(foreground);
  for(UINT layer=0;layer<5;layer++){
   if(layer==2&&world.magic[3]>0)Full(fogPs.Get());
   auto flush=[&](){if(batch.empty())return;D3D11_MAPPED_SUBRESOURCE m{};Check(r.context->Map(instances.Get(),0,D3D11_MAP_WRITE_DISCARD,0,&m),"map effects");memcpy(m.pData,batch.data(),batch.size()*sizeof(Effect));r.context->Unmap(instances.Get(),0);auto vb=instances.Get();UINT stride=sizeof(Effect),offset=0;r.context->IASetVertexBuffers(0,1,&vb,&stride,&offset);r.context->IASetInputLayout(layout.Get());r.context->VSSetShader(vs.Get(),nullptr,0);r.context->PSSetShader(ps.Get(),nullptr,0);r.context->DrawInstanced(6,(UINT)batch.size(),0,0);batch.clear();};
   for(const auto& e:commands)if(e.flags[3]==layer){batch.push_back(e);if(batch.size()==4096)flush();}flush();
  }
  Full(frontPs.Get());Unbind();
 }
};
