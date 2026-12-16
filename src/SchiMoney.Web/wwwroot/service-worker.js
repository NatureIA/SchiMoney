/* ATLAS PWA: never cache authenticated HTML, forms, financial endpoints or SQL data. */
const CACHE_NAME = 'atlas-business-static-v4';
const STATIC_ASSETS = ['/css/site.css', '/css/theme.css', '/css/business.css', '/js/site.js', '/js/theme.js', '/js/mobile-account.js', '/js/toast.js', '/js/intelligence.js', '/js/atlas-manual.js', '/js/atlas-management.js', '/js/atlas-capabilities.js', '/js/notifications.js', '/js/notification-center.js', '/js/pwa.js', '/manifest.webmanifest', '/icons/atlas-lockup.svg', '/icons/atlas-lockup-light.svg', '/icons/atlas-app.svg', '/icons/atlas-192.png', '/icons/atlas-512.png'];
self.addEventListener('install', event => {
  event.waitUntil(caches.open(CACHE_NAME).then(cache => cache.addAll(STATIC_ASSETS)).then(() => self.skipWaiting()));
});
self.addEventListener('activate', event => {
  event.waitUntil(caches.keys().then(keys => Promise.all(keys.filter(key => (key.startsWith('atlas-static-') || key.startsWith('atlas-work-static-') || key.startsWith('atlas-business-static-')) && key !== CACHE_NAME).map(key => caches.delete(key)))).then(() => self.clients.claim()));
});
self.addEventListener('fetch', event => {
  const request = event.request;
  if (request.method !== 'GET' || request.mode === 'navigate') return;
  const url = new URL(request.url);
  if (url.origin !== self.location.origin || !STATIC_ASSETS.includes(url.pathname) || request.headers.has('authorization')) return;
  event.respondWith(fetch(request).then(response => {
    if (response.ok && response.type === 'basic') {
      const copy = response.clone();
      event.waitUntil(caches.open(CACHE_NAME).then(cache => cache.put(request, copy)));
    }
    return response;
  }).catch(() => caches.match(request)));
});

/* Push notifications only; existing installation/cache lifecycle remains unchanged. */
self.addEventListener('push', event => {
  let payload={title:'ATLAS Business',body:'Você possui despesas pendentes de baixa.',url:'/Expenses?status=pending',tag:'atlas-pending-expenses'};
  try { if(event.data) payload={...payload,...event.data.json()}; } catch (_) {}
  const safeUrl=typeof payload.url==='string' && payload.url.startsWith('/') && !payload.url.startsWith('//')
    ?payload.url:'/Expenses?status=pending';
  event.waitUntil((async()=>{
    await self.registration.showNotification(String(payload.title).slice(0,90),{
      body:String(payload.body).slice(0,180),
      icon:'/icons/atlas-192.png',
      badge:'/icons/atlas-192.png',
      tag:typeof payload.tag==='string' ? payload.tag.slice(0,80) : 'atlas-pending-expenses',
      renotify:true,
      data:{url:safeUrl}
    });
    // Signed acknowledgement differentiates display API success from push-provider acceptance.
    if(payload.receipt){
      try{
        await fetch('/api/push/receipt',{
          method:'POST',headers:{'Content-Type':'application/json'},
          body:JSON.stringify(payload.receipt),cache:'no-store'
        });
      }catch(error){ console.warn('ATLAS push receipt unavailable',error); }
    }
  })());
});
self.addEventListener('notificationclick',event=>{
  event.notification.close();
  const target=new URL(event.notification.data?.url||'/Expenses?status=pending',self.location.origin).href;
  event.waitUntil((async()=>{
    const windows=await clients.matchAll({type:'window',includeUncontrolled:true});
    for(const windowClient of windows){
      if(windowClient.url.startsWith(self.location.origin)){
        await windowClient.navigate(target);
        return windowClient.focus();
      }
    }
    return clients.openWindow(target);
  })());
});
