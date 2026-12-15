'use strict';
(() => {
  const sessions = window.sessions = new Map();
  const bridge = window.chrome.webview;
  let current;
  function send(s, type, extra = {}) {
    if (s && sessions.get(s.id) === s)
      bridge.postMessage({ id:s.id, generation:s.generation, type, ...extra });
  }
  function fit(s) {
    if (!s || !s.div.isConnected || s.div.clientWidth < 80 || s.div.clientHeight < 40) return;
    s.fit.fit();
  }
  function show(s) {
    if (current && current !== s) {
      current.term.blur();
      current.div.classList.remove('selected');
    }
    current = s;
    s.div.classList.add('selected');
    fit(s);
    s.term.refresh(0,s.term.rows-1);
    s.term.focus();
    requestAnimationFrame(() => { if(current === s) fit(s); });
  }
  function destroy(s) {
    if (current === s) current = undefined;
    sessions.delete(s.id);
    s.term.dispose();
    s.div.remove();
  }
  function add(m) {
    const div = document.createElement('div');
    div.className = 'pane';
    document.body.appendChild(div);
    const term = new Terminal({
      cursorBlink:false, cursorStyle:'block', cursorInactiveStyle:'outline',
      fontFamily:'Cascadia Mono, Consolas, Microsoft YaHei UI, monospace',
      fontSize:m.fontSize, lineHeight:1.12, scrollback:5000, allowProposedApi:false,
      allowTransparency:false, rightClickSelectsWord:false, disableStdin:true,
      theme:{ background:'#112033', foreground:'#E0EAF5', cursor:'#58E6C3', cursorAccent:'#112033',
        selectionBackground:'#36567A', black:'#223348', red:'#FF8087', green:'#66E1B8', yellow:'#EEC46E',
        blue:'#74AEFF', magenta:'#CC94F4', cyan:'#65D7DF', white:'#DCE9F7', brightBlack:'#859DB7',
        brightRed:'#FF9F9F', brightGreen:'#97F6BF', brightYellow:'#FFD994', brightBlue:'#91C0FF',
        brightMagenta:'#DCA6FF', brightCyan:'#95EFF6', brightWhite:'#FFFFFF' }
    });
    const s = { term, div, fit:new FitAddon.FitAddon(), id:m.id, generation:m.generation };
    sessions.set(m.id,s);
    term.loadAddon(s.fit);
    term.open(div);
    // Terminal output never controls the clipboard, navigates to URLs or changes tab identity.
    for (const osc of [8,52]) term.parser.registerOscHandler(osc, () => true);
    term.onResize(({cols,rows}) => send(s,'size',{cols,rows}));
    term.onData(text => send(s,'data',{text}));
    term.onBinary(data => send(s,'binary',{text:btoa(data)}));
    term.attachCustomKeyEventHandler(e => {
      if (e.type !== 'keydown' || !e.ctrlKey || e.altKey || e.metaKey) return true;
      const key=e.key.toLowerCase();
      let type = (key==='+' || key==='=') ? 'larger' : key==='-' ? 'smaller' : key==='0' ? 'resetSize' :
        key==='tab' ? (e.shiftKey ? 'prev':'next') :
        e.shiftKey ? ({t:'new',w:'close',c:'copy',v:'paste'})[key] : null;
      if (!type) return true;
      e.preventDefault();
      send(s,type,type==='copy' ? {text:term.getSelection()} : {});
      return false;
    });
    fit(s);
    if (m.active) show(s);
    send(s,'opened',{cols:term.cols,rows:term.rows});
  }
  // Intercept native paste before xterm so multiline commands get reviewed in the host.
  document.addEventListener('paste', e => {
    e.preventDefault();
    e.stopImmediatePropagation();
    if (e.isTrusted && current) send(current,'paste');
  },true);
  document.addEventListener('contextmenu', e => {
    e.preventDefault();
    if (e.isTrusted && current) send(current,'menu',{text:current.term.getSelection()});
  });
  let raf=0;
  new ResizeObserver(() => {
    cancelAnimationFrame(raf);
    raf=requestAnimationFrame(() => fit(current));
  }).observe(document.body);
  bridge.addEventListener('message', ({data:m}) => {
    const s=sessions.get(m.id);
    if(m.type==='open') {
      if(s) destroy(s);
      try { add(m); } catch (error) { bridge.postMessage({type:'error',id:m.id,generation:m.generation,text:String(error)}); }
      return;
    }
    if(!s || m.generation!==s.generation) return;
    switch(m.type) {
      case 'font':
        if (s.term.options.fontSize!==m.fontSize) {
          s.term.options.fontSize=m.fontSize;
          fit(s);
          if(current===s) requestAnimationFrame(()=>fit(s));
        }
        break;
      case 'focus': show(s); break;
      case 'drop': destroy(s); break;
      case 'enable': s.term.options.disableStdin=false; break;
      case 'clear': s.term.clear(); break;
      case 'copy': send(s,'copy',{text:s.term.getSelection()}); break;
      case 'paste': if(current===s) s.term.paste(m.text); break;
      case 'output':
        s.term.write(Uint8Array.from(atob(m.text), c=>c.charCodeAt(0)),()=>send(s,'ack'));
        break;
      case 'end':
        s.term.options.disableStdin=true;
        s.term.write('\r\n\x1b[0m\x1b[?25h\x1b[38;2;154;180;207m'+m.text+'\x1b[0m\r\n');
        break;
    }
  });
  bridge.postMessage({type:'ready'});
})();
