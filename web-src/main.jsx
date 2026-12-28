import React, {useState,useLayoutEffect,useRef} from "react"
import {createRoot} from "react-dom/client"
import {GlassCard} from "liquid-card"
import {Winter} from "./winter"

const steps=[
  {title:"Как поделиться песней",hint:"Откройте библиотеку с вашими треками.",button:"Песни",icon:"library",id:"vm-songs"},
  {title:"Мои песни",hint:"Выберите трек, чтобы увидеть доступные действия.",button:"Зимний вечер",icon:"note",id:"vm-track"},
  {title:"Зимний вечер",hint:"Откройте меню и посмотрите, как можно отправить песню.",button:"Поделиться песней",icon:"share",id:"vm-share"}
]
const formats=[
  {name:"Песня в подарок",icon:"gift",id:"vm-gift",note:"Добавьте фото и личное поздравление."},
  {name:"Видео для сторис",icon:"video",id:"vm-video",note:"Выберите короткий отрывок для публикации в истории."},
  {name:"Страница песни",icon:"link",id:"vm-link",note:"По ссылке можно послушать трек целиком."}
]
const paths={
  library:"M3 5v14 M7 4v15 M11 4v15 M15 5l3.5-1L22 18l-3.5 1z",
  note:"M8 17V6l12-3v11 M8 9l12-3 M8 17a3.5 2.8 0 1 1-7 0 3.5 2.8 0 0 1 7 0 M20 14a3.5 2.8 0 1 1-7 0 3.5 2.8 0 0 1 7 0",
  share:"M8 13a3 3 0 1 1-6 0 3 3 0 0 1 6 0M21 5a3 3 0 1 1-6 0 3 3 0 0 1 6 0M21 19a3 3 0 1 1-6 0 3 3 0 0 1 6 0M7.5 11.5l8-5M7.7 14.3l7.6 3.4",
  arrow:"M4 12h16m-7-7 7 7-7 7",
  reset:"M3 5v6h6 M3 11a9 9 0 1 1 2.2 7",
  gift:"M2 8h20v4H2z M4 12v9h16v-9 M12 8v13 M12 8C2 8 4 1 8 3q3 1 4 5c10 0 8-7 4-5q-3 1-4 5",
  video:"M7 2h10q2 0 2 2v16q0 2-2 2H7q-2 0-2-2V4q0-2 2-2 M10 9l5 3-5 3z",
  link:"M10 13a4 4 0 0 0 6 0l4-4a4.25 4.25 0 0 0-6-6l-2 2M14 11a4 4 0 0 0-6 0l-4 4a4.25 4.25 0 0 0 6 6l2-2",
  shield:"M12 2 4 5v6q0 7 8 11 8-4 8-11V5z M9 12l2 2 4-4",
  check:"M4 12l5 5L20 6"
}
function Icon({name,size=21}){
 return <svg width={size} height={size} viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true"><path d={paths[name]}/></svg>
}
function Brand(){
 return <div className="brand"><svg width="38" height="38" viewBox="0 0 40 40" aria-hidden="true" fill="none" stroke="currentColor" strokeWidth="3.9" strokeLinecap="round">{[7,16,28,20,32,16,7].map((v,i)=><path key={i} d={`M${2.9+i*5.7} ${20-v/2}v${v}`}/>)}</svg>Сонграйтер</div>
}
function App(){
 const [step,setStep]=useState(0),[choice,setChoice]=useState(-1)
 const current=steps[step]
 const selected=useRef(null),keyboard=useRef(false)
 function move(event,next){keyboard.current=event.detail===0;setChoice(-1);setStep(next)}
 useLayoutEffect(()=>{if(keyboard.current)selected.current?.focus({preventScroll:true})},[step])
 return <>
   <Winter/>
   <div className="stage">
     <header>
       <Brand/>
       <span className="tag"><i/>Репетиция</span>
     </header>
     <GlassCard className="shell" surface="frosted" adaptive={false} tintColor="#08142891" tintAmount={.28}>
       <div className="artwork" aria-hidden="true">
         <div className="record"><i/></div>
         <div className="sleeve"><Winter cover/></div>
       </div>
       <main key={step} className={current?"lesson":"menu"}>
         {current?<><div className="progress"><span>Шаг {step+1} из 3</span>
           <div aria-hidden="true">{steps.map((s,i)=><i key={i} className={i<=step?"on":""}/>)}</div>
         </div>
           <h1>{current.title}</h1>
           <p>{current.hint}</p>
           <button className="go" id={current.id} aria-label={current.button} onClick={e=>move(e,step+1)} ref={selected}>
             <Icon name={current.icon} size={23}/><span>{current.button}</span><Icon name="arrow"/>
           </button></>:<>
           <p className="track"><Icon name="note" size={17}/>Зимний вечер</p>
           <h1>Три формата</h1>
           <div className="formats">{formats.map(({name,id,icon},i)=>
             <button key={id} id={id} aria-label={name} aria-pressed={choice===i} ref={i===0?selected:null}
               onClick={()=>setChoice(i===choice?-1:i)}>
               <Icon name={icon}/><span>{name}</span><Icon name={choice===i?"check":"arrow"} size={18}/>
             </button>
           )}</div>
           <p role="status" className="note">{choice<0?"Выберите формат, чтобы узнать больше.":formats[choice].note}</p>
         </>}
       </main>
     </GlassCard>
     <footer>
       <div><Icon name="shield" size={17}/>Учебный пример без отправки данных</div>
       {step>0&&<button id="vm-reset" onClick={e=>move(e,0)}><Icon name="reset" size={16}/>Начать заново</button>}
     </footer>
   </div>
 </>
}
createRoot(document.getElementById("root")).render(<App/>)
