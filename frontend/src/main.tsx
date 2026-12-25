import React, { useEffect, useState } from 'react';
import { createRoot } from 'react-dom/client';
import './style.css';
type Room = { id: number; name: string; capacity: number; active: boolean };
type Booking = { id: number; roomId: number; startsAt: string; endsAt: string; ownerId: string };
const API = import.meta.env.VITE_API_URL || 'http://localhost:8080';
function App() {
 const [session, setSession] = useState(() => ({ token: '', controller: new AbortController() }));
 const currentSession = React.useRef(session);
 const { token } = session;
 const isCurrent = () => currentSession.current === session && !session.controller.signal.aborted;
 const [rooms,setRooms]=useState<Room[]>([]); const [bookings,setBookings]=useState<Booking[]>([]);
 const [room,setRoom]=useState(''); const [start,setStart]=useState(''); const [end,setEnd]=useState('');
 const [error,setError]=useState(''); const [busy,setBusy]=useState(false);
 function changeToken(value: string) {
  if (value === currentSession.current.token) return;
  currentSession.current.controller.abort();
  const next = { token: value, controller: new AbortController() };
  currentSession.current = next;
  setSession(next);
  setRooms([]); setBookings([]); setRoom(''); setStart(''); setEnd(''); setError(''); setBusy(false);
 }
 async function request(path:string, options:RequestInit={}) {
  if (!isCurrent()) throw new Error('Sessão alterada.');
  const res=await fetch(API+path,{...options,signal:session.controller.signal,headers:{'Content-Type':'application/json',Authorization:'Bearer '+token,...options.headers}});
  // Response bodies may contain information irrelevant to the active user.
  if(!res.ok) throw new Error('HTTP '+res.status);
  return res.status===204?null:res.json();
 }
 async function refresh(){
  if (!token || !isCurrent()) return;
  try {
   const [r,b]=await Promise.all([request('/api/rooms'),request('/api/bookings')]);
   if(!isCurrent())return; setRooms(r);setBookings(b);setError('');
  } catch(e) { if(isCurrent())setError(String(e)); }
 }
 useEffect(()=>{if(!token)return; const timer=setTimeout(()=>void refresh(),350);return ()=>clearTimeout(timer);},[session]);
 async function reserve(e:React.FormEvent){
  e.preventDefault(); if(!token || !isCurrent()) return; setError('');
  if(!room||!start||!end||!Number.isFinite(Date.parse(start))||!Number.isFinite(Date.parse(end))){setError('Preencha a sala e os horários válidos.');return;}
  if(Date.parse(end)<=Date.parse(start)){setError('O horário de término deve ser posterior ao início.');return;}
  setBusy(true);
  try {await request('/api/bookings',{method:'POST',body:JSON.stringify({roomId:Number(room),startsAt:new Date(start).toISOString(),endsAt:new Date(end).toISOString()})}); if(isCurrent())await refresh();}
  catch(e){if(isCurrent())setError(String(e));} finally{if(isCurrent())setBusy(false);}
 }
 async function cancel(id:number){
  if(!token || !isCurrent() || !confirm('Cancelar esta reserva?'))return;setError('');
  try{await request('/api/bookings/'+id,{method:'DELETE'});if(isCurrent())await refresh();}catch(e){if(isCurrent())setError(String(e));}
 }
 return <main><header><h1>Reserva Salas</h1><p>Gestão de espaços e equipamentos</p></header><section><label>Token JWT de acesso <input aria-label="Token JWT" type="password" value={token} onChange={e=>changeToken(e.target.value)} placeholder="Cole um token emitido pelo provedor de identidade"/></label><p className="hint">A autenticação depende de um emissor JWT configurado no servidor.</p></section>{error&&<p role="alert" className="error">{error}</p>}<section><h2>Nova reserva</h2><form onSubmit={reserve}><label>Sala<select required value={room} onChange={e=>setRoom(e.target.value)}><option value="">Selecione</option>{rooms.filter(r=>r.active).map(r=><option key={r.id} value={r.id}>{r.name} · {r.capacity} pessoas</option>)}</select></label><label>Início<input type="datetime-local" required value={start} onChange={e=>setStart(e.target.value)}/></label><label>Fim<input type="datetime-local" required value={end} onChange={e=>setEnd(e.target.value)}/></label><button disabled={!token || busy}>Reservar</button></form></section><section><h2>Reservas</h2>{bookings.length===0?<p>Nenhuma reserva cadastrada.</p>:<ul>{bookings.map(b=><li key={b.id}><span><strong>{rooms.find(r=>r.id===b.roomId)?.name||'Sala '+b.roomId}</strong><small>{new Date(b.startsAt).toLocaleString('pt-BR')} — {new Date(b.endsAt).toLocaleString('pt-BR')}</small></span><button onClick={()=>void cancel(b.id)}>Cancelar</button></li>)}</ul>}<button className="secondary" disabled={!token} onClick={()=>void refresh()}>Atualizar</button></section></main>;
}
createRoot(document.getElementById('root')!).render(<React.StrictMode><App/></React.StrictMode>);
