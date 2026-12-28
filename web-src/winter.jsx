import React,{useLayoutEffect,useRef} from 'react'

// A still illustration drawn at display resolution. No remote image or media decoder.
export function Winter({cover=false}){
  const ref=useRef(null)
  useLayoutEffect(()=>{
    const el=ref.current
    function paint(){
      const w=el.clientWidth,h=el.clientHeight,px=Math.min(devicePixelRatio,2,2400/Math.max(w,h))
      if(!w||!h)return
      el.width=Math.round(w*px);el.height=Math.round(h*px)
      const c=el.getContext('2d')
      c.scale(w*px/1000,h*px/1000)
      let seed=cover?4242:177
      const random=()=>((seed=Math.imul(seed,1664525)+1013904223>>>0)/4294967296)
      const {sin,cos}=Math
      function fill(x,y,width,height,color){c.fillStyle=color;c.fillRect(x,y,width,height)}
      function disk(x,y,r,color){
        c.fillStyle=color;c.beginPath();c.ellipse(x,y,r*h/w,r,0,0,Math.PI*2);c.fill()
      }
      function halo(x,y,r,color){
        const g=c.createRadialGradient(x,y,0,x,y,r)
        g.addColorStop(0,color);g.addColorStop(1,'transparent')
        fill(x-r,y-r,2*r,2*r,g)
      }
      function shape(color,coords){
        c.beginPath();for(const [x,y] of coords)c.lineTo(x,y)
        c.closePath();c.fillStyle=color;c.fill()
      }
      const gradient=c.createLinearGradient(0,0,0,1000)
      const tones=cover?['#10193b','#16506d','#4385a5','#f8aa87','#243754']:['#070e20','#0b1730','#15304b','#2b3849','#050a16']
      tones.forEach((color,i)=>gradient.addColorStop([0,.31,.53,.72,1][i],color))
      fill(0,0,1000,1000,gradient)
      c.globalCompositeOperation='screen'
      halo(cover?820:50,250,420,cover?'#a46b8059':'#05698e90')
      halo(800,440,500,cover?'#df82534b':'#95619449')
      for(let layer=0;layer<3;layer++){
        for(let x=-200;x<1200;x++){
          const bend=35*sin(x*.013)+16*sin(.023*x)+75*sin(.006*x+.4)
          const y=(cover?348:385)-x*.115+bend+(layer-1)*(60+32*sin(.016*x))
          const t=200+50*sin(x*.02)+random()*40
          const g=c.createLinearGradient(x,y-t,x+75,y+75)
          const color=layer===0?'105,66,209':layer===1?'25,224,183':'50,125,195'
          g.addColorStop(0,'transparent');g.addColorStop(.64,'rgba('+color+',.14)')
          g.addColorStop(.8,'rgba('+color+',.53)');g.addColorStop(1,'transparent')
          c.globalAlpha=(.26+.2*cos((x+layer*58)*.015)+random()*.19)*(cover?1.28:.88)
          shape(g,[[x,y-t],[x+1.45,y-t],[x+76.45,y+75],[x+75,y+75]])
        }
      }
      for(let i=0;i<(cover?490:1000);i++){
        const x=random()*1000,y=random()*790,r=(random()**5*2+.37)*(cover?1.5:.94)
        c.globalAlpha=random()*.7+.18
        disk(x,y,r,'#f9ebe0')
        if(r>1.92){halo(x,y,9,'#a8dcff9c');fill(x-.28,y-5,.56,10,'#d6ffff88')}
      }
      c.globalAlpha=1;c.globalCompositeOperation='source-over'
      if(cover){
        halo(687,320,240,'#ffe5a784');halo(687,320,120,'#ffedd6c2')
        disk(687,320,72,'#fff1cd')
        halo(560,630,310,'#ffbf8daa')
      }
      function fir(x,y,h,color){
        const s=cover?1:Math.min(1,1.35*horizon)
        fill(x-.009*h,y-h,.018*h,h,color)
        for(let j=0;j<10;j++){
          const b=h*(.2+j*.08),width=b*(.135+random()*.086)*s,yy=y-h+b
          shape(color,[[x,yy-.33*h],[x-width*.74,yy-.06*h],[x-width,yy],[x,yy-.045*h],[x+width*.93,yy-.01*h],[x+width*.7,yy-.072*h]])
        }
      }
      const horizon=h/w
      function ridge(base,amp,freq,phase,color,trees=0){
        const points=[]
        for(let i=0;i<=640;i++){
          const x=i/640*1000
          const y=base+amp*(sin(x*freq+phase)+.33*cos(.027*x+.3+phase)+.15*sin(x*.045)+.037*sin(.3*x)+.08*random())
          points.push([x,y])
          if(trees&&random()<.45)fir(x,y+5,10+random()*trees,color)
        }
        shape(color,[[0,1100],...points,[1000,1100]])
      }
      if(cover){
        ridge(566,74,.009,3.51,'#76627e')
        ridge(595,60,.0099,3.8,'#494f74')
        ridge(660,74,.007,3.6,'#293e5f',48)
        ridge(725,45,.009,4,'#142b4c',97)
        ridge(785,42,.0065,4.4,'#a5bfd4')
        ridge(845,50,.007,3.4,'#7496b7')
        // A warmly lit cottage with a snowy roof and its reflection on the drift.
        halo(520,708,190,'#ffa25e89')
        fill(423,700,210,108,'#372035');fill(440,682,17,38,'#251f34')
        shape('#482030',[[525,701],[578,648],[633,701],[633,798],[525,798]])
        shape('#192034',[[402,723],[453,650],[580,650],[527,723]])
        shape('#fee1c4',[[395,719],[450,642],[580,642],[649,717],[633,717],[578,661],[528,719]])
        for(let x of [442,484,557,596]){
          fill(x,739,19,30,'#ffc174');fill(x+8,739,3,30,'#9f5341')
          halo(x+9,757,54,'#ffa33396')
        }
        disk(578,698,10,'#ffc579');halo(578,698,36,'#ffa33370')
        shape('#e4d5cc',[[370,805],[470,788],[596,796],[815,755],[890,830],[390,830]])
        ridge(853,27,.005,5.8,'#829fbd')
        ridge(899,26,.006,5.5,'#3d6287')
        for(let i=0;i<35;i++){
          const x=random()<.5?random()*375:720+random()*300
          fir(x,800+random()*120,90+random()*260,'#102941')
        }
        ridge(957,55,.0059,5,'#091d34')
        for(let x of [0,97,166,897,956,1000])fir(x,970,440+random()*360,'#06192b')
        for(let i=0;i<250;i++)disk(random()*1000,random()*1000,random()*3,'#faecdeae')
      }else{
        ridge(676,64,.012,2,'#232c47');ridge(698,65,.011,3.6,'#18273e')
        ridge(750,50,.01,4.7,'#101d33',50);ridge(840,54,.01,4.4,'#0b1426',75)
        ridge(960,76,.009,4.4,'#060e1d',172)
        for(let i=0;i<14;i++)fir(i<7?random()*108:1000-random()*88,1030,168+random()*290,'#050d1b')
      }
    }
    paint()
    const resize=new ResizeObserver(()=>paint());resize.observe(el)
    return ()=>resize.disconnect()
  },[cover])
  return <canvas className={cover?'art':'sky'} aria-hidden="true" ref={ref}/>
}
