from pathlib import Path
from bs4 import BeautifulSoup
import re
from hashlib import sha256
from copy import deepcopy

pages = ['home','servers','settings','subscriptions','routing','gaming','cores','logs']
sources = sorted(Path('stitch_unityedge_vpn_client_interface').glob('*/code.html'))
docs = [BeautifulSoup(file.read_text(encoding='utf8'),'html.parser') for file in sources]
root = docs[0]
Path('ui-tools/theme.cjs').write_text(root.select_one('#tailwind-config').string + """
module.exports.content = ['./ui/index.html','./ui/app.js']
module.exports.plugins = [require('@tailwindcss/forms')]
""",encoding='utf8')
for doc in docs:
    for tag in doc.select('script, link'):
        tag.decompose()
    for node in doc.select('[data-design-text-token]'):
        del node['data-design-text-token']
    for node in doc.select('img'):
        node['src']='logo.png'
    for node in doc.select('svg[aria-label^="Germany"]'):
        node.decompose()
root.title.string='UnityRay'
for heading in root.find_all(string=lambda value: value and value.strip() == 'UnityEdge'):
    heading.replace_with(str(heading).replace('UnityEdge','UnityRay'))
for path in ['theme.css','app.css']:
    root.head.append(root.new_tag('link',rel='stylesheet',href=path))
root.body['class']='bg-surface-dim text-on-surface font-body antialiased'
root.body.div['id']='frame'
root.header.decompose()
nav=['home','servers','subscriptions','routing','gaming','cores','logs','settings']
for a,page in zip(root.aside.select('a'),nav):
    a['href']='#'+page
    a['class']=root.aside.select('a')[1]['class']
    a.attrs.pop('aria-current',None)
for label in root.aside.find_all(string=re.compile('v2.4.0|PRO CLIENT')):
    if 'PRO' in label:
        label.replace_with('DESKTOP')
    else:
        label.parent['id']='app-version'
        label.replace_with('')
workspace=root.main.parent
workspace['id']='workspace'
for page,doc in zip(pages,docs):
    main=doc.main
    main['id']=page
    if page=='home':
        picker=main.select_one('#quick-server-select').parent.parent
        picker.clear()
        picker['class']='md:col-span-7 picker-area'
        picker.append(BeautifulSoup("""
          <button id="quick-server-select" type="button" aria-haspopup="dialog" aria-expanded="false" aria-controls="server-picker">
            <span class="picker-heading"><span id="picker-title">Selected server</span><span id="picker-source"></span></span>
            <span class="picker-main">
              <span id="picker-flag"></span>
              <span class="picker-identity"><strong id="server-name"></strong><span id="server-location"></span></span>
              <span class="picker-signal"><span class="material-symbols-outlined">signal_cellular_alt</span><span id="server-latency"></span></span>
              <span class="material-symbols-outlined picker-arrow">expand_more</span>
            </span>
          </button>
        """,'html.parser'))
        root.body.append(BeautifulSoup("""
          <div popover="auto" id="server-picker" role="dialog" aria-label="Choose a server">
            <label class="picker-search"><span class="material-symbols-outlined">search</span>
              <input type="search" placeholder="Search servers or protocols" id="picker-query" autocomplete="off"/>
            </label>
            <div class="picker-tools"><span id="picker-count"></span><button id="picker-sort" type="button" aria-pressed="false">Lowest delay</button></div>
            <div id="picker-list"></div>
          </div>
        """,'html.parser'))
        stats=main.select_one('#stat-up-speed').parent.parent
        stats.clear()
        stats['class']='traffic-grid'
        for label,key in [('Direct','direct'),('Proxy','proxy')]:
            row=root.new_tag('div',id='traffic-'+key)
            row.append(root.new_tag('strong'))
            row.strong.string=label
            for title,metric in [('Download','down'),('Upload','up'),('Total Down','received'),('Total Up','sent')]:
                cell=root.new_tag('div')
                cell.append(title)
                cell.append(root.new_tag('span',id=key+'-'+metric))
                row.append(cell)
            stats.append(row)
        stats.append(root.new_tag('small',id='traffic-note',hidden=''))
        modes=main.select_one('[data-mode=tun]').parent
        option=root.new_tag('button',type='button')
        option['data-mode']='proxifier'
        option.string='Proxifier'
        modes.append(option)
        quick=main.select('[data-quick-toggle]')[2].parent
        limit=deepcopy(quick)
        limit.find(string='Kill Switch').replace_with('WebRTC Limiter')
        limit.select_one('.material-symbols-outlined').string='shield'
        quick.insert_after(limit)
        main.select_one('section').insert_before(BeautifulSoup("""
        <div id="protection-strip" hidden>
          <span class="material-symbols-outlined" aria-hidden="true">shield</span>
          <span id="protection-summary"></span>
          <button id="release-lock" type="button" hidden>Release lock</button>
        </div>""",'html.parser'))
        main.select_one('[role=progressbar]').parent['id']='subscription-bar'
        main.select_one('#toggle-ip-btn').parent.decompose()
        main.select_one('#down-line').find_parent('svg').parent.parent.replace_with(BeautifulSoup("""
        <section id="live-apps" hidden>
          <div class="app-head"><strong>Network activity <small id="apps-count"></small></strong>
            <span id="apps-state"></span></div>
          <div id="apps-list" tabindex="0" aria-label="Applications using UnityEdge"></div>
          <div id="apps-sleep">
            <svg viewBox="0 0 68 60" width="68" height="60" aria-hidden="true">
              <path d="M40 47A23 23 0 1 1 29 8A21 21 0 0 0 48 39Q45 44 40 47Z" fill="#26375e" stroke="#98bfff" stroke-width="2"/>
              <g stroke="#b9dafa" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" fill="none">
                <path d="M11 31q3 4 6 0m5 1q3 4 6 0m-11 7q3 2 6 0"/>
                <path class="sleep-z" d="M37 22h7l-7 7h7M49 8h10L49 18h10"/>
              </g>
            </svg>
            <div><strong>App monitor is sleeping</strong>
              <p>Proxifier handles app connections. Total traffic is still tracked.</p></div>
          </div>
        </section>
        """,'html.parser'))
    else:
        main['hidden']=''
        workspace.append(main.extract())
    if page=='settings':
        kill=main.select_one('[data-setting=killSwitch]').parent
        limit=deepcopy(kill)
        for row,key,label,description in [
            (kill,'killSwitch','Kill Switch','Block connections outside UnityEdge across Windows. Uses Global Proxy while enabled. Disconnect manually to release.'),
            (limit,'webRtc','WebRTC Limiter','Block non-local UDP in detected browsers. Calls and QUIC may stop working. This does not hide every local IP.')]:
            labels=row.div.find_all('span')
            labels[0].string=label
            labels[1].string=description
            row.button['aria-label']=label
            row.button['data-setting']=key
            row.button['aria-checked']='false'
        kill.insert_after(limit)
        theme=main.select_one('#panel-appearance select')
        theme['id']='theme-select'
        theme['aria-label']='Theme'
        theme.clear()
        default=root.new_tag('option',value='default')
        default.string='Default'
        theme.append(default)
        main.find(string='Theme Surface').replace_with('Theme')
        main.find(string='Dark navy gaming aesthetic tailored for Windows 11.').replace_with('UnityRay · Dark Navy')
    if page=='servers':
        main.find(string='Ping').replace_with('Real Delay')
        main.find(string='Test All').replace_with('Test All · HTTPS')
        main.find(string='Quality').replace_with('Favorite')
        main.select_one('#server-list').clear()
        main.select_one('#filter-country').decompose()
        main.select_one('#context-menu').decompose()
    if page=='subscriptions':
        dialog=doc.select_one('#sub-dialog')
        root.body.append(dialog.extract())
        dialog.select_one('#input-sub-url')['type']='password'
        dialog.select_one('#input-sub-name').attrs.pop('required',None)
        dialog.select_one('#toggle-auto-update').parent.decompose()
        dialog.select_one('#input-sub-interval').parent.decompose()
        main.find(string=re.compile('HWID')).replace_with('HTTPS subscription, share link or Xray outbound JSON')
        dialog.select_one('label[for=input-sub-url]').string='Subscription URL, share link or Xray JSON'
    if page=='routing':
        main.select_one('#rules-list').clear()
        main.select_one('#toggle-db-auto').parent.replace_with(BeautifulSoup('<span id="db-status" class="text-label-sm text-primary"></span>','html.parser'))
        grid=main.select_one('.db-updated').parent.parent.parent
        grid.clear()
        grid['id']='db-files'
        grid['class']=['grid','grid-cols-1','md:grid-cols-2','gap-gutter-sm']
    if page=='gaming':
        main.find(string='Find Lowest Ping').replace_with('Find Lowest Delay')
        main.find(string='Current Ping').replace_with('Real Delay')
        main.find(string='Live Latency History (ms)').replace_with('HTTPS delay history (ms)')
        options=main.select_one('#toggle-udp-opt').parent
        options.clear()
        options['id']='gaming-summary'
        main.find(string=re.compile('Full Cone')).replace_with('UDP via TUN')
        main.find(string=re.compile('Min 16')).parent['id']='range'
        main.select_one('svg').clear()
        main.select_one('svg')['id']='history'
    if page=='cores':
        main.find_all(recursive=False)[-1].decompose()
        for t in main.select('[data-reinstall]'):
            t.decompose()
    if page=='logs':
        main.select_one('#log-rows').clear()
    for t in main.select('button,input,select,textarea'):
        t['disabled']=''
        t['title']='Not available in this build'
    for field in main.select('#socks-port, #http-port'):
        field['value']='10808'
        field.attrs.pop('disabled',None)
        field['readonly']=''
        field['title']='Shared local HTTP and SOCKS5 port'
for dialog in root.select('dialog:not(#sub-dialog)'):
    dialog.decompose()
root.body.append(root.new_tag('output',id='notice',hidden=''))
root.body.append(root.new_tag('script',src='details.js'))
root.body.append(root.new_tag('script',src='app.js'))
for asset in root.select('link[href],script[src]'):
    key='src' if asset.name=='script' else 'href'
    asset[key]+='?v='+sha256((Path('ui')/asset[key]).read_bytes()).hexdigest()[:10]
output=str(root).replace('viewbox=', 'viewBox=').replace('preserveaspectratio=', 'preserveAspectRatio=')
Path('ui/index.html').write_text(output,encoding='utf8')
