(() => {
  'use strict';
  // The header badge carries no financial data. All queries use the signed-in
  // session, are scoped server-side and never cache private notification lists.
  const badge=document.getElementById('atlasNotificationBadge');
  if(!badge)return;
  async function refresh(){
    if(document.hidden)return;
    try{
      const response=await fetch('/Notifications/UnreadCount',{
        credentials:'same-origin',cache:'no-store',
        headers:{'Accept':'application/json'}
      });
      if(!response.ok)throw new Error('Notificações indisponíveis');
      const data=await response.json();
      const count=Math.max(0,Number(data.unread)||0);
      badge.hidden=count===0;
      badge.textContent=count>99?'99+':String(count);
      const bell=badge.closest('a');
      if(bell)bell.setAttribute('aria-label',count
        ?'Abrir Central de Notificações: '+count+' não lida(s)'
        :'Abrir Central de Notificações');
    }catch(_){badge.hidden=true;}
  }
  refresh();
  document.addEventListener('visibilitychange',()=>{if(!document.hidden)refresh();});
  const interval=window.setInterval(refresh,60000);
  window.addEventListener('pagehide',()=>window.clearInterval(interval),{once:true});
})();
