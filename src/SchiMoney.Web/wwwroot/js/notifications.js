(() => {
  'use strict';
  const invite=document.getElementById('atlasPushInvite');
  if(!invite)return;
  const accept=document.getElementById('atlasPushAccept');
  const later=document.getElementById('atlasPushLater');
  const feedback=document.getElementById('atlasPushInviteFeedback');
  const token=invite.querySelector('input[name="__RequestVerificationToken"]')?.value||'';
  const dismissalKey='atlas-push-invite-dismissed-v1';
  const supported=window.isSecureContext && 'serviceWorker' in navigator &&
    'PushManager' in window && 'Notification' in window;
  const message=value=>{feedback.textContent=value;};
  const toBytes=key=>{
    const base64=key.replace(/-/g,'+').replace(/_/g,'/');
    const binary=atob(base64.padEnd(Math.ceil(base64.length/4)*4,'='));
    return Uint8Array.from(binary,c=>c.charCodeAt(0));
  };
  const post=async payload=>{
    const response=await fetch('/api/push/subscribe',{
      method:'POST',credentials:'same-origin',
      headers:{'Content-Type':'application/json','RequestVerificationToken':token},
      body:JSON.stringify(payload)
    });
    if(!response.ok)throw new Error('Falha ao registrar notificações ('+response.status+').');
  };
  async function registerSubscription(registration,publicKey,userInitiated=false){
    const old=await registration.pushManager.getSubscription();
    const subscription=old||await registration.pushManager.subscribe({
      userVisibleOnly:true,applicationServerKey:toBytes(publicKey)
    });
    const json=subscription.toJSON();
    try{
      await post({
        endpoint:subscription.endpoint,
        p256dh:json.keys?.p256dh||'',
        auth:json.keys?.auth||'',
        userInitiated
      });
    }catch(error){
      if(!old)await subscription.unsubscribe().catch(()=>{});
      throw error;
    }
  }
  function close(){
    invite.hidden=true;
    document.body.classList.remove('atlas-push-invite-open');
  }
  function show(){
    invite.hidden=false;
    document.body.classList.add('atlas-push-invite-open');
    accept.focus();
  }
  async function init(){
    if(!supported || Notification.permission==='denied')return;
    try{
      const response=await fetch('/api/push/config',{credentials:'same-origin',cache:'no-store'});
      if(!response.ok)return;
      const config=await response.json();
      if(!config.enabled || !config.publicKey || !config.pushEnabled)return;
      const registration=await navigator.serviceWorker.register(
        '/service-worker.js',{scope:'/',updateViaCache:'none'});
      await navigator.serviceWorker.ready;
      const existing=await registration.pushManager.getSubscription();
      if(existing && Notification.permission==='granted'){
        await registerSubscription(registration,config.publicKey);
        return;
      }
      // Permission already granted: register without another user interaction.
      if(Notification.permission==='granted'){
        await registerSubscription(registration,config.publicKey);
        return;
      }
      try{if(localStorage.getItem(dismissalKey)==='yes')return;}catch(_){}
      // Browser policies require the native permission request to originate from a click.
      show();
      later.addEventListener('click',()=>{
        try{localStorage.setItem(dismissalKey,'yes');}catch(_){}
        close();
      });
      accept.addEventListener('click',async()=>{
        accept.disabled=true;
        message('Solicitando autorização ao dispositivo...');
        try{
          const permission=await Notification.requestPermission();
          if(permission!=='granted'){
            message('Permissão não concedida. Você pode autorizá-la nas configurações do navegador.');
            accept.disabled=false;
            return;
          }
          message('Registrando o dispositivo...');
          await registerSubscription(registration,config.publicKey,true);
          try{localStorage.removeItem(dismissalKey);}catch(_){}
          close();
        }catch(error){
          message(error.message||'Não foi possível ativar notificações.');
          accept.disabled=false;
        }
      });
    }catch(error){
      console.warn('ATLAS: notificações indisponíveis',error);
      close();
    }
  }
  const status=document.getElementById('atlasPushStatus');
  const testButton=document.getElementById('atlasPushTest');
  async function statusCheck(){
    if(!status)return;
    try{
      const response=await fetch('/api/push/status',{credentials:'same-origin',cache:'no-store'});
      if(!response.ok)throw new Error('Consulta falhou.');
      const x=await response.json();
      status.textContent=!x.configured?'Notificações não configuradas no servidor'
        :!x.pushEnabled?'Alertas no dispositivo desativados nas suas preferências'
        :x.activeDevices===0?'Nenhum dispositivo ativo registrado'
        :x.overdue+' despesa(s) vencida(s) · '+x.activeDevices+' dispositivo(s) ativo(s)'+
          (x.lastDisplayedUtc?' · Última exibição confirmada: '+new Date(x.lastDisplayedUtc).toLocaleString('pt-BR')
           :x.lastAcceptedUtc?' · Envio aceito, aguardando confirmação do dispositivo'
           :' · Nenhum envio confirmado');
    }catch(e){status.textContent='Status de notificações indisponível';}
  }
  if(testButton)testButton.addEventListener('click',async()=>{
    testButton.disabled=true;
    if(status)status.textContent='Tentando enviar notificação…';
    try{
      if(!supported||Notification.permission!=='granted')
        throw new Error('Notificações não autorizadas neste navegador');
      const registration=await navigator.serviceWorker.ready;
      const sub=await registration.pushManager.getSubscription();
      if(!sub)throw new Error('Este navegador não possui assinatura');
      const response=await fetch('/api/push/test',{method:'POST',credentials:'same-origin',
        headers:{'Content-Type':'application/json','RequestVerificationToken':token},
        body:JSON.stringify({endpoint:sub.endpoint})});
      const x=await response.json();
      if(status)status.textContent=x.message||'Erro no teste';
    }catch(e){if(status)status.textContent=e.message||'Falha no teste';}
    finally{testButton.disabled=false;}
  });
  const enableButton=document.getElementById('atlasPushEnable');
  const actionFeedback=document.getElementById('atlasPushActionFeedback');
  if(enableButton)enableButton.addEventListener('click',async()=>{
    enableButton.disabled=true;
    const explain=text=>{if(actionFeedback)actionFeedback.textContent=text;};
    try{
      if(enableButton.dataset.pushEnabled!=='true')throw new Error('Ative "Notificações no dispositivo" e salve as preferências antes de continuar.');
      if(!supported)throw new Error('Este navegador não suporta Web Push ou não está em HTTPS.');
      if(Notification.permission==='denied')
        throw new Error('As notificações estão bloqueadas no navegador. Libere a permissão nas configurações do dispositivo.');
      // The native prompt, when needed, starts directly from the user's click.
      if(Notification.permission==='default'){
        const permission=await Notification.requestPermission();
        if(permission!=='granted')throw new Error('Permissão não concedida pelo dispositivo.');
      }
      const response=await fetch('/api/push/config',{credentials:'same-origin',cache:'no-store'});
      if(!response.ok)throw new Error('Não foi possível consultar o servidor de notificações.');
      const config=await response.json();
      if(!config.pushEnabled)throw new Error('Marque "Notificações no dispositivo" e salve as preferências.');
      if(!config.enabled || !config.publicKey)
        throw new Error('Notificações Web Push ainda não configuradas no servidor.');
      explain('Registrando este dispositivo…');
      const registration=await navigator.serviceWorker.register(
        '/service-worker.js',{scope:'/',updateViaCache:'none'});
      await registerSubscription(registration,config.publicKey,true);
      explain('Dispositivo registrado. O ATLAS enviará alertas quando houver pendências relevantes.');
      try{localStorage.removeItem(dismissalKey);}catch(_){}
      statusCheck();
    }catch(error){explain(error.message||'Não foi possível ativar este dispositivo.');}
    finally{enableButton.disabled=false;}
  });
  statusCheck();
  init();
})();
