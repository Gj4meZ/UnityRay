from pathlib import Path
from bs4 import BeautifulSoup
import re
from hashlib import sha256
from copy import deepcopy

pages = ['home','servers','settings','subscriptions','routing','gaming','cores','logs']
sources = sorted(Path('ui-templates').glob('*/code.html'))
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
        mode=main.select_one('[data-mode=tun]').parent.parent
        mode['id']='home-mode'
        mode.parent['id']='home-selectors'
        connection=main.select_one('#power-button').parent.parent.parent
        connection['id']='connection-card'
        connection.append(BeautifulSoup("""
          <div id="simple-ports" hidden>
            <span>Local <strong id="local-port-value">10808</strong></span>
            <button type="button" id="simple-lan" title="Open LAN sharing settings">LAN <strong id="simple-lan-value">OFF</strong></button>
          </div>
          <button type="button" id="simple-whoer" hidden title="Open whoer.net in your browser">
            Whoer <span class="material-symbols-outlined" aria-hidden="true">open_in_new</span>
          </button>
        """,'html.parser'))
        main.select_one('#status-badge').insert_after(BeautifulSoup("""
          <div id="simple-network" hidden>
            <div id="simple-ping"><span>Live ping</span><span id="simple-ping-value">—</span></div>
            <div id="simple-ip"><span id="simple-ip-label">Public IP</span><span id="simple-ip-flag" hidden></span>
              <span id="simple-ip-value" title="IP lookup via ipwho.is">—</span></div>
          </div>
        """,'html.parser'))
        main.select_one('#stat-up-speed').find_parent('section')['id']='home-traffic'
        main.select_one('[data-quick-toggle]').parent.parent.parent['id']='home-options'
        main.insert(0, BeautifulSoup("""
        <div id="view-toolbar">
          <div class="simple-brand"><img src="logo.png" alt="" width="32" height="32"><strong>UnityRay</strong></div>
          <button type="button" id="simple-mode" aria-pressed="false">Simple Mode</button>
          <button type="button" id="simple-menu-button" popovertarget="simple-menu" aria-controls="simple-menu" aria-expanded="false" aria-label="Open pages">
            <span class="material-symbols-outlined" aria-hidden="true">menu</span>
          </button>
        </div>
        <div id="simple-controls">
          <span id="simple-selection"></span>
          <button type="button" id="simple-more" aria-expanded="false" aria-controls="home-selectors home-options live-apps">Options</button>
        </div>
        """,'html.parser'))
        main.select_one('#home-traffic').insert_after(main.select_one('#simple-controls').extract())
        menu=root.new_tag('nav', id='simple-menu', popover='auto')
        menu['aria-label']='Application pages'
        for key,label in zip(nav,['Home','Servers','Subscriptions','Routing','Gaming','Core Manager','Logs','Settings']):
            link=root.new_tag('a',href='#'+key)
            link.string=label
            menu.append(link)
        root.body.append(menu)
        picker=main.select_one('#quick-server-select').parent.parent
        picker.clear()
        picker['class']='md:col-span-7 picker-area'
        picker.append(BeautifulSoup("""
          <div id="picker-actions-row">
          <button id="quick-server-select" type="button" popovertarget="server-picker" aria-haspopup="dialog" aria-expanded="false" aria-controls="server-picker">
            <span class="picker-heading"><span id="picker-title">Selected server</span><span id="picker-source"></span></span>
            <span class="picker-main">
              <span id="picker-flag"></span>
              <span class="picker-identity"><strong id="server-name"></strong><span id="server-location"></span></span>
              <span class="picker-signal"><span class="material-symbols-outlined">signal_cellular_alt</span><span id="server-latency"></span></span>
              <span class="material-symbols-outlined picker-arrow">expand_more</span>
            </span>
          </button>
          </div>
          <div id="picker-subscription" hidden>
            <dl id="picker-usage">
              <div><dt>Used</dt><dd id="picker-used">—</dd></div>
              <div><dt>Remaining</dt><dd id="picker-remaining">—</dd></div>
              <div><dt>Time left</dt><dd id="picker-days">—</dd></div>
            </dl>
          </div>
        """,'html.parser'))
        root.body.append(BeautifulSoup("""
          <div popover="auto" id="server-picker" role="dialog" aria-label="Choose a server">
            <label class="picker-search"><span class="material-symbols-outlined">search</span>
              <input type="search" placeholder="Search servers" aria-label="Search servers or protocols" id="picker-query" autocomplete="off"/>
            </label>
            <div class="picker-tools">
              <span id="picker-count" role="status"></span>
              <div class="picker-actions">
                <button id="picker-sort" type="button" aria-pressed="false">Lowest delay</button>
                <button id="picker-test" type="button">Test All</button>
              </div>
            </div>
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
        for index,(control,description) in enumerate(zip(main.select('[data-quick-toggle]'),[
            'Use the Gaming TUN preset for games that need a full tunnel.',
            'Send matching Iranian destinations directly and route other traffic through the proxy.',
            'Block traffic outside UnityRay. If the connection drops, use Release lock to restore access.',
            'Limit UDP from detected browsers to reduce WebRTC IP leaks. Calls may be affected.'
        ])):
            row=control.parent
            row['class']=row.get('class',[])+['quick-option']
            tooltip=root.new_tag('span',id='quick-help-'+str(index),role='tooltip')
            tooltip['class']='quick-help'
            tooltip.string=description
            row.append(tooltip)
            control['aria-describedby']=tooltip['id']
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
            (kill,'killSwitch','Kill Switch','Block connections outside UnityRay. Iran Direct can run through the active core. Disconnect manually to release.'),
            (limit,'webRtc','WebRTC Limiter','Block non-local UDP in detected browsers. Calls and QUIC may stop working. This does not hide every local IP.')]:
            labels=row.div.find_all('span')
            labels[0].string=label
            labels[1].string=description
            row.button['aria-label']=label
            row.button['data-setting']=key
            row.button['aria-checked']='false'
        kill.insert_after(limit)
        main.select_one('[data-setting=allowLan]').parent.replace_with(BeautifulSoup("""
        <div id="lan-settings" class="setting-row">
          <div class="lan-heading">
            <div><strong>LAN sharing</strong><p>Share the HTTP and SOCKS5 proxy with devices on a trusted Wi-Fi or Ethernet network.</p></div>
            <button type="button" id="allow-lan" role="switch" aria-checked="false" aria-label="Allow LAN sharing"><span></span></button>
          </div>
          <div class="lan-fields">
            <label for="lan-port">LAN port</label>
            <input id="lan-port" type="number" min="1" max="65535" step="1" value="10808" required>
            <button type="button" id="lan-apply">Apply</button>
          </div>
          <small id="lan-addresses"></small>
        </div>
        """,'html.parser'))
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
        dialog.select_one('#input-sub-url')['placeholder']='Paste your subscription URL or share link'
        dialog.select_one('#input-sub-name').attrs.pop('required',None)
        dialog.select_one('#toggle-auto-update').parent.decompose()
        dialog.select_one('#input-sub-interval').parent.decompose()
        main.find(string=re.compile('HWID')).replace_with('HTTPS subscription, share link or Xray outbound JSON')
        dialog.select_one('label[for=input-sub-url]').string='Subscription URL, share link or Xray JSON'
    if page=='routing':
        main.select_one('#btn-add-rule').decompose()
        main.select_one('[data-profile=direct]').decompose()
        main.select_one('[data-profile=custom]').decompose()
        main.select_one('[data-rule-filter=App]').decompose()
        main.select_one('[aria-label="Routing profiles"]').insert_before(BeautifulSoup("""
        <section id="app-routing" aria-labelledby="app-routing-title">
          <div class="app-routing-header">
            <h2 id="app-routing-title">Application routing</h2>
          </div>
          <div class="app-routing-tools">
            <label for="new-app-route-action">Action for new apps</label>
            <select id="new-app-route-action"><option value="direct">Direct</option><option value="vpn">VPN</option></select>
            <button type="button" class="action" id="add-app-route">Choose apps</button>
          </div>
          <p>Direct bypasses the remote server. VPN overrides Iran Direct for the selected app. Changing rules reconnects an active session.</p>
          <div id="app-route-list"></div>
        </section>
        """,'html.parser'))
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
