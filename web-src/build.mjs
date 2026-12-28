// Keep downloaded libraries and build tools outside the installer. Requires Git,
// Node 22+, Python with FontTools and Brotli. The resulting HTML runs offline.
import {execFileSync as exec} from "node:child_process"
import {readFileSync as read,writeFileSync as write,mkdtempSync,mkdirSync,rmSync,readdirSync} from "node:fs"
import {tmpdir} from "node:os"
import {join,resolve} from "node:path"
import {createRequire} from "node:module"
const modules=resolve(process.env.REHEARSAL_MODULES || "node_modules")
const {buildSync}=createRequire(import.meta.url)(join(modules,"esbuild"))
const pinned="64e81488d06060c6e5d3a4625a25d8fcf31afc0b"
const temp=mkdtempSync(join(tmpdir(),"rehearsal-"))
const upstream=process.env.LIQUID_GLASS_ROOT||join(temp,"glass")
const output=resolve("../Rehearsal")
mkdirSync(output,{recursive:true})
try{
 if(!process.env.LIQUID_GLASS_ROOT){
  exec("git",["init","-q",upstream])
  exec("git",["-C",upstream,"fetch","--depth=1","--filter=blob:none","https://github.com/bilalgursen/liquid-glass.git",pinned])
  exec("git",["-C",upstream,"checkout","FETCH_HEAD","--","package.json","src/components/liquid-glass"])
 }
 const bundle=buildSync({
  entryPoints:["main.jsx"],nodePaths:[modules],
  alias:{react:join(modules,"react"),"liquid-card":resolve(upstream,"src/components/liquid-glass/glass-card.tsx")},
  define:{"process.env.NODE_ENV":'"production"'},jsx:"automatic",target:"chrome115",
  write:false,minify:true,charset:"utf8",bundle:true,legalComments:"none"
 }).outputFiles[0].text
 const fonts=["Regular","Bold"].map((weight,i)=>{
  const dest=join(temp,weight+".woff2")
  exec(process.env.PYTHON||"python",["-m","fontTools.subset","../Fonts/Manrope-"+weight+".ttf","--flavor=woff2","--unicodes=U+0020-007E,U+0400-045F,U+2010-202F,U+00AB,U+00BB,U+00A0,U+00B7","--output-file="+dest])
  return '@font-face{font-family:Manrope;font-weight:'+(i?700:400)+';src:url(data:font/woff2;base64,'+read(dest).toString("base64")+') format("woff2")}'
 }).join("")
 const licenses=readdirSync(join(output,'licenses')).sort().map(n=>read(join(output,'licenses',n),"utf8")).join("\n")
 const html=`<!doctype html>
<html lang="ru" class="dark"><head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1">
<meta http-equiv="Content-Security-Policy" content="default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; font-src data:; img-src data:; base-uri 'none'; form-action 'none'">
<title>Сонграйтер · Репетиция 4.0</title>
<link rel="icon" href="data:,">
<style>${fonts}\n${read("style.css","utf8")}</style></head>
<body><div id="root"></div><script>${bundle.replace(/<\/script/gi,"<\\/script")}</script></body>
<!--\n${licenses.replaceAll("--","- -")}\n-->
</html>\n`
 write(join(output,"Sufler-Rehearsal.html"),html)
 console.log("HTML",Buffer.byteLength(html),"bytes")
} finally {rmSync(temp,{recursive:true,force:true})}
