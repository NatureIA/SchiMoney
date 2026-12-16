(() => {
  'use strict';
  const toggle=document.getElementById('atlasMobileAccountButton');
  const desktopToggle=document.getElementById('atlasDesktopAccountButton');
  const panel=document.getElementById('atlasMobileAccountPanel');
  const mobile=window.matchMedia('(max-width:760px)');
  const root=document.documentElement;
  const modern=()=>root.getAttribute('data-atlas-desktop-layout')==='modern';
  const enhancedView=()=>mobile.matches||modern();
  const activeToggle=()=>mobile.matches?toggle:desktopToggle;
  const toggles=[toggle,desktopToggle].filter(Boolean);
  if(toggle&&panel){
    const layers=[...panel.querySelectorAll('[data-account-layer]')];
    const layer=name=>{
      layers.forEach(node=>{node.hidden=node.dataset.accountLayer!==name;});
      panel.setAttribute('aria-label',name==='root'?'Minha conta':name==='settings'?'Configurações':'Aparência');
      const active=layers.find(node=>!node.hidden);
      active?.querySelector('a,button')?.focus({preventScroll:true});
    };
    const close=(restore=false)=>{
      panel.hidden=true;
      toggles.forEach(button=>button.setAttribute('aria-expanded','false'));
      if(restore)activeToggle()?.focus({preventScroll:true});
    };
    toggles.forEach(button=>button.addEventListener('click',()=>{
      if(button!==activeToggle())return;
      if(!panel.hidden){close(true);return;}
      panel.hidden=false;
      button.setAttribute('aria-expanded','true');
      layer('root');
    }));
    panel.querySelectorAll('[data-account-open]').forEach(button=>{
      button.addEventListener('click',()=>layer(button.dataset.accountOpen));
    });
    document.addEventListener('pointerdown',event=>{
      if(!panel.hidden&&!panel.contains(event.target)&&!toggles.some(button=>button.contains(event.target)))close();
    });
    document.addEventListener('keydown',event=>{
      if(event.key==='Escape'&&!panel.hidden){event.preventDefault();close(true);}
    });
    const refresh=()=>{
      close();
      const active=activeToggle();
      active?.querySelectorAll('img[data-atlas-avatar]').forEach(img=>{
        if(img.dataset.loaded)return;
        img.dataset.loaded='true';
        img.addEventListener('load',()=>{img.hidden=false;});
        img.addEventListener('error',()=>{img.hidden=true;});
        img.src=img.dataset.src;
      });
    };
    refresh();
    if(mobile.addEventListener)mobile.addEventListener('change',refresh);else mobile.addListener(refresh);
  }

  const form=document.getElementById('atlasProfilePhotoForm');
  if(!form)return;
  const fileInput=document.getElementById('atlasProfilePhotoFile');
  const errorBox=document.getElementById('atlasProfilePhotoError');
  const button=form.querySelector('button[type="submit"]');
  const card=document.getElementById('atlasProfileCard');
  const preview=document.getElementById('atlasProfilePhotoPreview');
  const choose=document.getElementById('atlasProfilePhotoChoose');
  const chooseText=document.getElementById('atlasProfilePhotoChooseText');
  const cancel=document.getElementById('atlasProfilePhotoCancel');
  const status=document.getElementById('atlasProfilePhotoStatus');
  const hint=document.getElementById('atlasProfilePhotoHint');
  const hasPhoto=card?.dataset.hasPhoto==='true';
  let prepared=null,previewUrl=null,selectionVersion=0,saving=false;
  const enhanced=!!(card&&preview&&choose&&chooseText&&cancel&&status&&hint);
  function setPhotoState(state){
    if(!enhanced)return;
    card.dataset.photoState=state;
    const selected=state==='selected'||state==='saving';
    status.textContent=state==='preparing'?'Preparando sua foto…':state==='saving'?'Salvando sua foto…':selected?'✓ Foto selecionada':hasPhoto?'Foto de perfil salva':'Adicione uma foto para personalizar seu perfil.';
    hint.textContent=selected?'Confira sua foto e toque em Salvar foto.':'';
    hint.hidden=state!=='selected';
    chooseText.textContent=selected?'Escolher outra foto':hasPhoto?'Alterar foto':'Adicionar foto de perfil';
    choose.disabled=state==='preparing'||state==='saving';
    cancel.hidden=!(selected||state==='preparing');
    cancel.disabled=state==='saving';
    button.disabled=enhancedView()&&(state!=='selected');
  }
  function clearPreview(){
    if(!enhanced)return;
    preview.hidden=true;
    preview.removeAttribute('src');
    if(previewUrl)URL.revokeObjectURL(previewUrl);
    previewUrl=null;prepared=null;
  }
  function resetSelection(){
    selectionVersion++;
    clearPreview();
    fileInput.value='';
    errorBox.hidden=true;
    setPhotoState('idle');
  }
  async function prepareSelection(){
    const file=fileInput.files?.[0];
    const version=++selectionVersion;
    clearPreview();
    errorBox.hidden=true;
    if(!file){setPhotoState('idle');return;}
    setPhotoState('preparing');
    try{
      const blob=await crop(file);
      if(version!==selectionVersion)return;
      prepared=blob;
      previewUrl=URL.createObjectURL(blob);
      preview.src=previewUrl;
      preview.hidden=false;
      setPhotoState('selected');
    }catch(error){
      if(version!==selectionVersion)return;
      resetSelection();
      report(error instanceof Error?error.message:'Não foi possível abrir a foto. Escolha outra.');
    }
  }
  if(enhanced){
    card.dataset.photoEnhanced='true';
    setPhotoState('idle');
    choose.addEventListener('click',()=>fileInput.click());
    cancel.addEventListener('click',resetSelection);
    fileInput.addEventListener('change',()=>{if(enhancedView()&&!saving)prepareSelection();});
    const syncPhotoViewport=()=>{
      if(saving)return;
      if(enhancedView()){if(fileInput.files?.[0])prepareSelection();else setPhotoState('idle');}
      else{selectionVersion++;clearPreview();setPhotoState('idle');button.disabled=false;}
    };
    if(mobile.addEventListener)mobile.addEventListener('change',syncPhotoViewport);else mobile.addListener(syncPhotoViewport);
  }
  const report=message=>{
    errorBox.textContent=message;errorBox.hidden=false;
    window.AtlasToast?.show(message,'error');
  };
  async function crop(file){
    if(!['image/jpeg','image/png','image/webp'].includes(file.type)||file.size>15*1024*1024)
      throw new Error('Escolha uma imagem JPG, PNG ou WebP de até 15 MB.');
    const url=URL.createObjectURL(file);
    try{
      const image=new Image();
      image.src=url;
      await image.decode();
      if(!image.naturalWidth||!image.naturalHeight)throw new Error('Imagem inválida.');
      const side=Math.min(image.naturalWidth,image.naturalHeight);
      const canvas=document.createElement('canvas');canvas.width=256;canvas.height=256;
      const ctx=canvas.getContext('2d');
      if(!ctx)throw new Error('Seu navegador não consegue processar a foto.');
      ctx.fillStyle='#ffffff';ctx.fillRect(0,0,256,256);
      ctx.drawImage(image,(image.naturalWidth-side)/2,(image.naturalHeight-side)/2,side,side,0,0,256,256);
      const blob=await new Promise(resolve=>canvas.toBlob(resolve,'image/webp',.82));
      if(!blob||blob.size>131072)throw new Error('Não foi possível compactar a foto. Escolha outra imagem.');
      return blob;
    }finally{URL.revokeObjectURL(url);}
  }
  form.addEventListener('submit',async event=>{
    event.preventDefault();
    const file=fileInput.files?.[0];
    if(!file||button.disabled||saving)return;
    if(enhanced&&enhancedView()&&!prepared)return;
    saving=true;
    if(enhanced&&enhancedView())setPhotoState('saving');
    button.disabled=true;errorBox.hidden=true;button.textContent='Salvando…';
    try{
      const photo=enhanced&&enhancedView()&&prepared?prepared:await crop(file);
      const data=new FormData(form);
      data.set('photo',photo,photo.type==='image/webp'?'profile.webp':'profile.png');
      const response=await fetch(form.action,{method:'POST',body:data,credentials:'same-origin',cache:'no-store'});
      if(response.redirected){window.location.assign(response.url);return;}
      const result=await response.json().catch(()=>null);
      if(!response.ok||result?.success!==true)throw new Error(result?.error||'Não foi possível salvar a foto. Tente novamente.');
      window.location.reload();
    }catch(error){report(error instanceof Error?error.message:'Não foi possível salvar a foto.');}
    finally{
      saving=false;
      button.textContent='Salvar foto';
      if(enhanced&&enhancedView())setPhotoState(prepared?'selected':'idle');
      else button.disabled=false;
    }
  });
})();
