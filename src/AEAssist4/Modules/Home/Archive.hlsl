// The archive is a single offscreen scene. World units are shared with ArchiveCamera.
cbuffer Scene : register(b0) { float4 state[32]; }
RWTexture2D<float4> outputImage : register(u0);
static const float3 paper = float3(.934,.915,.900);
static const float3 cream = float3(1,.985,.957);
static const float3 amber = float3(.684,.393,.172);
static const float3 ash = float3(.423,.387,.378);
static const float3 ink = float3(.116,.104,.091);
static const float3 warm = float3(.685,.539,.383);
#define rise state[1].z
#define turn state[1].w
#define clarity state[3].w
#define clockTime state[2].w
#define selected state[2].y

float noise(float2 p) {
    float3 n=frac(p.xyx*float3(.1031,.103,.0973));
    n+=dot(n,n.yzx+33.33);
    return frac((n.x+n.y)*n.z)-.5;
}
float mask(float d) { return saturate(.5-d); }
float sq(float x) { return x*x; }
float rect(float2 p,float2 h) {
    float2 q=abs(p)-h;
    return max(q.x,q.y);
}
float segment(float2 p,float2 a,float2 b) {
    float2 v=b-a;
    return length(p-a-v*saturate(dot(p-a,v)/dot(v,v)));
}
float bolt(float2 p,float r) {
    float d=length(p)/r;
    return -.21*exp(-sq((d-1)*7)) + .13*exp(-sq((d-.71)*7))
        -.42*exp(-sq(d*2.2))+.34*exp(-dot(p+.13*r,p+.13*r)/(.059*r*r));
}

// Analytic intersection with the beveled case's bounding planes.
float hitBox(float3 ro,float3 inv,float3 halfSize,out float3 n) {
    float3 t=-ro*inv, w=abs(inv)*halfSize;
    float3 lo=t-w, hi=t+w;
    float start=max(lo.x,max(lo.y,lo.z)), stop=min(hi.x,min(hi.y,hi.z));
    n=-sign(inv)*step(start.xxx,lo);
    return (stop>=start && start>0)?start:10000;
}

// The two inserts have different polycarbonate walls and amber liners.
// Trace from the frosted cover to the inside cylinder, using the refracted ray.
float3 reel(float3 base,float3 ray,float2 pos,float r,bool small,float grain) {
    float3 transmitted=refract(ray,float3(0,0,1),1.0/1.49);
    float2 p=pos+transmitted.xy*9;
    float d=length(p)/r;
    if(d>1.52) return base;
    float2 radial=p/max(.001,length(p));
    float inner=small?.40:.53;
    float haze=(1-clarity)*.18+.015;
    float thickness=smoothstep(inner-haze,inner+haze,d)*(1-smoothstep(.95-haze,1+haze,d));
    float3 outColor=base;
    float3 soft=lerp(base,small?float3(.50,.36,.28):ash,.245*thickness);
    if(clarity<.001) return soft;
    // Intersect the bore to estimate contact darkening and thickness through its edge.
    float2 v=transmitted.xy;
    float b=dot(pos,v), a=max(dot(v,v),.00001);
    float disc=b*b-a*(dot(pos,pos)-sq(inner*r));
    float entry=(-b-sqrt(max(0,disc)))/a;
    float occlusion=disc>0?saturate(1-abs(entry-6)/6):0;
    float bevel=exp(-sq((d-.938)*16))-exp(-sq((d-inner-.042)*21));
    float3 normal=normalize(float3(radial*bevel*.8,1));
    float3 light=normalize(float3(-.6,.8,.8));
    float diffuse=dot(normal,light);
    float sheen=pow(saturate(dot(normal,normalize(light-ray))),6);
    float3 resin=lerp(base,small?float3(.462,.335,.29):float3(.578,.551,.544),small?.51:.37);
    resin+=(diffuse-.6)*.082+sheen*.051+grain*.045;
    resin-=.14*exp(-sq((d-.932)*22));
    resin+=.075*exp(-sq((d-.977)*42));
    resin-=.10*exp(-sq((d-.994)*69));
    float theta=atan2(p.y,p.x);
    if(small) {
        resin=lerp(resin,base,.72*smoothstep(.75,.93,d));
        resin-=.105*exp(-sq((d-.695)*11));
        resin+=.235*exp(-sq((d-.57)*27));
        resin=lerp(resin,amber+float3(.066,.065,.046)*radial.x,
                    1-smoothstep(.519,.552,d));
        outColor-=.20*exp(-sq((d-.313)*47));
    } else {
        resin=lerp(resin,ash+.06*radial.x,1-smoothstep(.56,.623,d));
        resin+=.119*exp(-sq((d-.631)*54))-.064*exp(-sq((d-.667)*63));
        float split=abs(sin(1.5*(theta+1.54+.062*clockTime)));
        resin-=.092*exp(-sq(split*37))*smoothstep(.678,.703,d);
        resin+=.077*exp(-sq((split-.043)*42))*smoothstep(.689,.72,d);
        float orange=(1-smoothstep(-.58,-.53,radial.x))*(1-smoothstep(.014,.031,abs(d-.575)));
        orange=max(orange,smoothstep(.08,.13,radial.x+radial.y*.76)*(1-smoothstep(.014,.031,abs(d-.976)))*step(-.05,radial.y));
        resin=lerp(resin,amber+.06*radial.x,orange*.94);
    }
    if(small) {
        resin-=.108*exp(-sq((d-.912)*37))+.145*exp(-sq((d-.982)*53));
        resin+=.058*exp(-sq((d-.861)*27));
    }
    float coverage=smoothstep(inner-.012,inner+.012,d)*(1-smoothstep(.99,1.01,d));
    outColor-=.074*exp(-sq((d-.92)*7))+.06*occlusion;
    outColor=lerp(outColor,resin,coverage);
    return lerp(soft,outColor,clarity);
}

float3 cover(float3 ray,float3 hit,float3 n,float grain) {
    float2 p=float2(hit.x,-hit.y);
    if(n.z<.5) return cream-.04+.052*n.y+.014*grain;
    float edge=min(min(p.x,426-p.x),min(p.y,280-p.y));
    float3 shell=float3(.906,.876,.848)+.021*(p.x/426-p.y/280);
    float2 center=float2(176,143), small=float2(308,92);
    shell-=.058*mask(abs(rect(p-float2(231,138),float2(134,87)))-.46);
    shell-=.076*mask(segment(p,float2(162,67),float2(301,45))-.41);
    shell-=.084*mask(segment(p,float2(216,209),float2(331,133))-.42);
    float2 film=(p-float2(203,132))/float2(92,87);
    shell-=(.042*mask((length(film)-1)*90)+.075*exp(-sq((length(film)-1)*95)))
        *smoothstep(220,261,p.x)*smoothstep(66,125,p.y);
    float3 local=float3(ray.x,-ray.y,ray.z);
    shell=reel(shell,local,p-center,79,false,grain);
    shell=reel(shell,local,p-small,49,true,grain);
    shell=lerp(shell,cream,.55*(1-clarity));
    shell+=.028*exp(-sq((p.x+p.y*.33-420*turn)/40))+.016*grain;
    float2 q=p-float2(218,139);
    float channel=max(rect(q,float2(188,123)),max(dot(q,float2(1,1))-282,-q.x-q.y-293));
    shell+=clarity*(.089*exp(-sq((channel+1.3)*1.1))-.123*exp(-sq(channel*1.33)));
    shell+=.082*exp(-edge*.16)-.12*exp(-sq((edge-1)*1.3));
    shell+=bolt(p-float2(416,12),7)+bolt(p-float2(11,269),7);
    shell+=clarity*.42*bolt(p-float2(365,237),10);
    float hatch=step(290,p.x)*step(p.x,364)*step(244,p.y)*step(p.y,256);
    shell-=hatch*.075*mask(abs(frac((p.x+p.y*.62)/6)-.5)*6-.7);
    shell=lerp(shell,float3(.79,.69,.58),mask(rect(p-float2(27,8),float2(11,8))));
    float3 label=cream-.1*mask(abs(p.y-42)-.48);
    shell=lerp(shell,label,mask(rect(p-float2(90,45.5),float2(44,18.5))));
    float scan=rise*(1-smoothstep(0,.6,turn));
    float d=segment(p,float2(50,229),float2(376,51));
    d=min(d,rect(abs(p-float2(213,140))-float2(185,101),3)+.9);
    return lerp(shell,ink,scan*mask(d-.75));
}

float3 scene(float2 uv,float grain) {
    float yaw=state[0].w, pitch=state[1].x;
    float3 back=float3(-sin(yaw)*cos(pitch),sin(pitch),cos(yaw)*cos(pitch));
    float3 right=float3(cos(yaw),0,sin(yaw));
    float3 up=cross(back,right);
    float3 ro=state[0].xyz+2440*back;
    float3 ray=normalize((uv.x-470)*right+(270-uv.y)*up-2440*state[1].y*back);
    float3 inv=rcp(ray+1e-7);
    float3 color=paper;
    float3 n;
    float3 box=float3(213,140,8);
    if(state[2].z>=0) {
        float3 top=state[3].xyz;
        float t=hitBox(ro-top-float3(213,-140,8),inv,box,n);
        if(t<9000) return cover(ray,ro+t*ray-top,n,grain);
    }
    // Traverse the ordered Z slabs front to back, skipping empty space above the rack.
    float startZ=ro.z+ray.z*max(0,(lerp(126,-4,turn)-ro.y)*inv.y);
    int first=min(37,(int)floor(startZ/40)+11);
    [loop] for(int k=0;k<16;k++) {
        int lane=first-k;
        if(lane< -7) break;
        float depth=(lane-11)*40;
        float x=ro.x+ray.x*(depth+8-ro.z)*inv.z;
        int row=(int)floor(x/448+.5);
        if(abs(row)>2 || (row==0 && lane==state[2].z)) continue;
        float h=row==0?state[4+clamp(lane,0,22)].x:(row<0?-60:-25)*(1-turn);
        float scan=state[27].y*1.7-(lane+11)*.027;
        h-=155*(1-smoothstep(0,.45,scan));
        h=lerp(h,-4-abs(lane-selected)*13,turn);
        float3 center=float3(448*row,h-140,depth+8);
        float t=hitBox(ro-center,inv,box,n);
        if(t>=9000) continue;
        float3 hit=ro+ray*t-center;
        float2 p=float2(hit.x+213,140-hit.y);
        float heat=lane==selected && row<=0 && row>=-1?max(state[2].x,rise)*(1-turn):0;
        float light=saturate(.58+.36*sin(x*.009+lane*.039));
        if(n.y>.5) {
            float z=(hit.z+8)/16;
            color=lerp(cream,warm,.17+.28*z+.14*light);
            color+=.12*exp(-sq(z*12))+.062*exp(-sq((z-.52)*3));
            color+=.12*mask(rect(float2(p.x-31,hit.z-4),float2(11,5)));
        } else if(n.x<-.5) {
            float z=(hit.z+8)/16;
            color=lerp(cream,warm,.15+.50*z);
            color+=.132*exp(-sq((z-.26)*4))-.046*exp(-sq((p.y-10)*.13));
        } else {
            float occlusion=.32+.48*smoothstep(0,47,p.y);
            color=lerp(cream,warm,occlusion);
            color+=.068*exp(-sq((p.y-2)/4))-.046*exp(-sq((p.y-47)/24));
            color+=.098*mask(rect(p-float2(31,8),float2(11,8)));
            color+=bolt(p-float2(416,11),4);
            if(heat>0 && row==0) {
                color=lerp(color,cream,.52*heat);
                color=lerp(color,cream,mask(rect(p-float2(90,45.5),float2(44,18.5))));
            }
        }
        color+=float3(.134,.078,.018)*heat*(n.z>.5?.18:1);
        color+=float3(.045,.024,.008)*exp(-sq((lane-selected)*1.1))*state[2].x;
        float fade=1-smoothstep(44+rise*146+turn*155,241+rise*126+turn*118,uv.y);
        fade=max(fade,smoothstep(368+turn*190,515+turn*180,uv.y));
        fade=max(fade,.78*smoothstep(233,504,abs(uv.x-470)));
        fade=max(fade,(row!=0||lane<selected)?turn:0);
        color=lerp(color,paper,fade);
        break;
    }
    return color+grain*.012;
}

[numthreads(8,8,1)]
void main(uint3 id:SV_DispatchThreadID) {
    uint w,h;
    outputImage.GetDimensions(w,h);
    if(id.x>=w || id.y>=h) return;
    float2 pixel=float2(940,540)/float2(w,h);
    float2 p=(float2(id.xy)+.5)*pixel;
    float grain=noise(id.xy);
    float3 color=.5*(scene(p+float2(.25,-.25)*pixel,grain)+scene(p+float2(-.25,.25)*pixel,grain));
    float marks=rect(float2(abs(frac((p.x-41.5)/180+.5)-.5)*180,abs(p.y-259.5)-23),2.4);
    if(abs(p.x-401)<8 && abs(selected-11)<=2) marks=20;
    marks=min(marks,segment(p,float2(470,297),float2(940,297))-.6);
    color=lerp(color,ink,mask(marks)*(1-rise));
    float2 crossPos=abs(p-float2(906,31));
    float closeMark=segment(crossPos,0,8)-.83;
    color=lerp(color,lerp(ink,amber,state[27].x),mask(closeMark));
    color=lerp(color,ink,mask(segment(p,float2(901,491),float2(916,491))-1.5));
    float ticks=rect(float2(abs(frac((p.x-725)/8+.5)-.5)*8,p.y-312),float2(.5,3));
    if(p.x<723 || p.x>903) ticks=20;
    float bar=segment(p,float2(698,301),float2(908,301))-.55;
    color=lerp(color,ink,mask(min(ticks,bar))*turn);
    color=lerp(color,amber,mask(min(length(p-float2(698,301))-2.5,rect(p-float2(725+8*selected,316),float2(1.5,7))))*turn);
    if(state[27].z>.5) {
        float edge=state[27].y*1200-80;
        float reveal=smoothstep(-110,80,edge-p.x);
        color=lerp(paper+.052*sin(3.14159*state[27].y),color,reveal);
        color=color.bgr;
    }
    outputImage[id.xy]=float4(color,1);
}
