// Adapta as redes ao motor de IA que já vem no Windows 10 (ONNX 9). Só muda o formato; os pesos ficam iguais.
// Uso: node adaptar.mjs yolox_nano.onnx detector.onnx   |   node adaptar.mjs osnet_ain_x1_0_msmt17.onnx pessoa.onnx
import fs from "fs";
const rd=(b,p)=>{let v=0n,s=0n,c;do{c=b[p++];v|=BigInt(c&127)<<s;s+=7n}while(c&128);return[Number(BigInt.asIntN(64,v)),p]};
const wr=v=>{v=BigInt.asUintN(64,BigInt(v));const a=[];do{a.push(Number(v&127n)|(v>127n?128:0));v>>=7n}while(v);return Buffer.from(a)};
const parse=b=>{const r=[];let p=0;while(p<b.length){const st=p;let t,v;[t,p]=rd(b,p);const w=t&7;if(w===0)[v,p]=rd(b,p);else if(w===2){let l;[l,p]=rd(b,p);v=b.subarray(p,p+l);p+=l}else if(w===5){v=b.subarray(p,p+4);p+=4}else{v=b.subarray(p,p+8);p+=8}r.push({f:t>>>3,v,raw:b.subarray(st,p)})}return r};
const num=(f,v)=>Buffer.concat([wr(f*8),wr(v)]),blob=(f,...v)=>{v=Buffer.concat(v.map(x=>Buffer.from(x)));return Buffer.concat([wr(f*8+2),wr(v.length),v])};
const ints=y=>{const r=[];for(const x of parse(y))if(x.f===3)r.push(x.v);else if(x.f===8){if(typeof x.v==="number")r.push(x.v);else{let p=0,v;while(p<x.v.length){[v,p]=rd(x.v,p);r.push(v)}}}return r};
const model=parse(fs.readFileSync(process.argv[2])),graph=parse(model.find(x=>x.f===7).v);
const nodes=graph.filter(x=>x.f===1).map(x=>{const f=parse(x.v);return{f,op:f.find(y=>y.f===4).v+"",i:f.filter(y=>y.f===1).map(y=>y.v+""),o:f.filter(y=>y.f===2).map(y=>y.v+""),a:f.filter(y=>y.f===5).map(y=>({n:parse(y.v).find(z=>z.f===1).v+"",v:y.v}))}});
const text=(n,s)=>blob(5,blob(1,n),blob(4,s),num(20,3));
const drop={MaxPool:["ceil_mode","dilations"],AveragePool:["ceil_mode"],BatchNormalization:["training_mode"],Reshape:["allowzero"]};
const extra=[];let input=null;
const make=(op,i,o,attrs)=>blob(1,...i.map(x=>blob(1,x)),...o.map(x=>blob(2,x)),blob(4,op),...attrs);
let keep=[];
const focus=nodes.find(n=>n.op==="Concat"&&n.i.every(i=>nodes.find(m=>m.o[0]===i)?.op==="Slice"));
for(const n of nodes){
 if(focus&&(n.op==="Slice"||n===focus))continue;                     // o app já entrega a imagem nesse formato
 if(["Shape","Gather","Unsqueeze"].includes(n.op)||n.op==="Concat"&&n.i.some(i=>nodes.find(m=>m.o[0]===i)?.op==="Unsqueeze"))continue;
 let i=n.i,op=n.op,a=n.a;
 if(op==="Reshape"&&!focus){i=[i[0],"forma_final"]}
 if(op==="Resize"){op="Upsample";i=[i[0],"escala_2x"];keep.push(make(op,i,n.o,[text("mode","nearest")]));continue}
 for(const x of a)if(x.n==="ceil_mode"&&ints(x.v)[0]||x.n==="dilations"&&op.endsWith("Pool")&&ints(x.v).some(v=>v!==1)||x.n==="axis"&&ints(x.v)[0]<0)throw Error(op+" "+x.n+" "+ints(x.v));
 keep.push(make(op,i,n.o,a.filter(x=>!(drop[op]||[]).includes(x.n)).map(x=>blob(5,x.v))));
}
const raw64=v=>{const b=Buffer.alloc(v.length*8);v.forEach((x,k)=>b.writeBigInt64LE(BigInt(x),k*8));return b};
if(focus){const b=Buffer.alloc(16);[1,1,2,2].forEach((x,k)=>b.writeFloatLE(x,k*4));extra.push(blob(5,num(1,4),num(2,1),blob(8,"escala_2x"),blob(9,b)))}
else extra.push(blob(5,num(1,2),num(2,7),blob(8,"forma_final"),blob(9,raw64([0,-1]))));
const shaped=(f,name,dims)=>blob(f,blob(1,name),blob(2,blob(1,num(1,1),blob(2,...dims.map(d=>blob(1,num(1,d)))))));
const inName=focus?focus.o[0]:nodes[0].i[0];
const rest=graph.filter(x=>![1,11,13].includes(x.f)).map(x=>x.raw);
const used=new Set(nodes.flatMap(n=>n.i));
console.log("entrada",inName,"saida",parse(graph.find(x=>x.f===12).v).find(x=>x.f===1).v+"",keep.length,"nós");
const g=[...keep,...rest,...extra,shaped(11,inName,focus?[1,12,208,208]:[1,3,256,128])];
fs.writeFileSync(process.argv[3],Buffer.concat([num(1,4),blob(8,num(2,9)),blob(2,"prime-cameras"),blob(7,...g)]));
