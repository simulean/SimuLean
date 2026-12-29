using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using SimuLean.Results.Charts;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// The Model Map as a file, by its extension: <c>.svg</c> (a diagram of shapes and text that a drawing program can edit),
    /// <c>.png</c> (a picture) or <c>.html</c> (one page that needs nothing else: move, zoom, search, and the decisions of what is
    /// clicked, <see cref="ModelMapHtml"/>). The picture and the diagram are drawn once, on the charts' canvases.
    /// </summary>
    internal static class ModelMapExport
    {
        private const float Margin = 24f, Top = 34f, Legend = 34f;
        // two pixels per point; a very large map gets fewer, since the picture is made at four times this size
        private const float PixelsPerPoint = 2f, MostPixels = 6e6f;

        /// <summary>Writes the objects of <paramref name="map"/> that are in <paramref name="shown"/> (null = all). A page also takes
        /// from <paramref name="logic"/> who sets and who reads each label (null = it does not say).</summary>
        public static void Save(ModelMap map, ICollection<ModelMap.Node> shown, ModelMapTheme theme, string title, string path, LogicSearch logic = null)
        {
            var nodes = map.Nodes.Where(n => shown == null || shown.Contains(n)).ToList();
            if (nodes.Count == 0) throw new InvalidOperationException("The map is empty: there is nothing to export.");
            var kept = new HashSet<ModelMap.Node>(nodes);
            var edges = map.Edges.Where(e => kept.Contains(e.From) && kept.Contains(e.To)).ToList();
            Rect all = ModelMap.Bounds(nodes);
            float width = Mathf.Max(all.width, 420f) + 2f * Margin, height = all.height + Top + Legend + 2f * Margin;
            switch (Path.GetExtension(path).ToLowerInvariant())
            {
                case ".svg":
                    var svg = new SvgCanvas(width, height, theme.Back);
                    Draw(svg, map, nodes, edges, theme, title, all, 1f);
                    svg.Save(path);
                    break;
                case ".png":
                    float scale = Mathf.Min(PixelsPerPoint, Mathf.Sqrt(MostPixels / (width * height)));
                    var png = new RasterCanvas(Mathf.CeilToInt(width * scale), Mathf.CeilToInt(height * scale), theme.Back);
                    Draw(png, map, nodes, edges, theme, title, all, scale);
                    File.WriteAllBytes(path, png.ToImage().ToPng());
                    break;
                case ".html":
                    File.WriteAllText(path, ModelMapHtml.Page(map, nodes, edges, title, theme == ModelMapTheme.Light, logic), new UTF8Encoding(false));
                    break;
                default: throw new ArgumentException("A map is exported as .html, .svg or .png.");
            }
        }

        private static void Draw(IChartCanvas c, ModelMap map, List<ModelMap.Node> nodes, List<ModelMap.Edge> edges, ModelMapTheme theme, string title, Rect all, float s)
        {
            float dx = Margin - all.xMin, dy = Margin + Top - all.yMin;
            (double x, double y) At(Vector2 p) => ((p.x + dx) * s, (p.y + dy) * s);
            c.Text(title, Margin * s, (Margin + 12f) * s, 17f * s, theme.Text, bold: true);

            foreach (var e in edges.OrderBy(e => ModelMap.IsFlow(e) ? 1 : 0))   // the flow over the rest
            {
                int line = theme.OnBack(theme.Line(SceneConnections.GroupOf(e.Kind)), ModelMap.IsFlow(e) ? 1f : 0.5f);
                var points = map.Path(e, out Vector2 way);
                c.Polyline(points.Select(At).ToList(), line, 1.5f * s);
                Vector2 tip = points[points.Count - 1], side = new Vector2(-way.y, way.x) * 3.5f;
                // the head as strokes that open from the tip: both canvases have lines, not triangles
                for (int k = -2; k <= 2; k++)
                {
                    var (x0, y0) = At(tip - way);
                    var (x1, y1) = At(tip - way * 7f + side * (k / 2f));
                    c.Line(x0, y0, x1, y1, line, 1.7f * s);
                }
            }
            foreach (var n in nodes)
            {
                var (x, y) = At(n.At);
                double w = ModelMap.Width * s, h = ModelMap.Height * s;
                c.Rect(x, y, w, h, theme.Border);
                c.Rect(x + s, y + s, w - 2 * s, h - 2 * s, theme.Box);
                c.Rect(x, y, 4 * s, h, theme.Kind(n.Kind));
                bool badge = n.Own + n.Checks > 0;
                c.Text(Fit(n.Name, 12f, true, ModelMap.Width - (badge ? 30f : 14f)), x + 9 * s, y + 15 * s, 12f * s, theme.Text, bold: true);
                c.Text(Fit(n.Type, 10f, false, ModelMap.Width - 14f), x + 9 * s, y + 28 * s, 10f * s, theme.Muted);
                if (!badge) continue;
                c.Rect(x + w - 16 * s, y + 3 * s, 13 * s, 13 * s, n.Checks > 0 ? theme.Note : theme.Badge);
                c.Text(n.Checks > 0 ? "!" : n.Own.ToString(), x + w - 9.5 * s, y + 13 * s, 9f * s, n.Checks > 0 ? 0x141414 : 0xFFFFFF, TextAlign.Middle, bold: true);
            }
            double at = Margin * s, under = (Margin + Top + all.height + Legend) * s;
            foreach (var g in Groups(edges))
            {
                c.Line(at, under - 4 * s, at + 22 * s, under - 4 * s, theme.Line(g), 2.5f * s);
                c.Text(g.ToString(), at + 28 * s, under, 11f * s, theme.Muted);
                at += 40 * s + c.Measure(g.ToString(), 11f * s) + 10 * s;
            }
        }

        /// <summary>The kinds of line there are, in the order of their enum: the legend.</summary>
        public static List<ConnectionGroup> Groups(IEnumerable<ModelMap.Edge> edges)
            => edges.Select(e => SceneConnections.GroupOf(e.Kind)).Distinct().OrderBy(g => g).ToList();

        /// <summary><paramref name="text"/> in <paramref name="width"/>, cut in the middle: names often differ only at the end.</summary>
        public static string Fit(string text, float size, bool bold, float width)
        {
            var font = bold ? ChartFonts.SemiBold : ChartFonts.Regular;
            if (string.IsNullOrEmpty(text) || font.Measure(text, size) <= width) return text;
            for (int kept = text.Length - 1; kept > 1; kept--)
            {
                string cut = text.Substring(0, (kept + 1) / 2).TrimEnd() + "…" + text.Substring(text.Length - kept / 2).TrimStart();
                if (font.Measure(cut, size) <= width) return cut;
            }
            return "…";
        }
    }

    /// <summary>The Model Map as one page for a browser, with everything in it (no other file, nothing from the network).</summary>
    internal static class ModelMapHtml
    {
        public static string Page(ModelMap map, List<ModelMap.Node> nodes, List<ModelMap.Edge> edges, string title, bool light, LogicSearch logic)
        {
            var index = new Dictionary<ModelMap.Node, int>();
            for (int i = 0; i < nodes.Count; i++) index[nodes[i]] = i;
            double R(float v) => Math.Round(v, 1);
            var ofOwner = new Dictionary<Logic.LogicOwner, int>();
            foreach (var n in nodes) if (n.Owner != null) ofOwner[n.Owner] = index[n];
            List<Logic.Decision> Own(Logic.LogicOwner o) => o.Decisions.Where(d => !d.IsDefault).ToList();
            // a place: the name of its object, its box (-1 = not drawn), its decision there (-1 = none) and the setting
            object[] Place(LogicSearch.Place p) => new object[]
            {
                p.Owner?.Name ?? "", p.Owner != null && ofOwner.TryGetValue(p.Owner, out int i) ? i : -1, p.Owner == null ? -1 : Own(p.Owner).IndexOf(p.Decision), p.Text,
            };
            object Theme(ModelMapTheme t)
            {
                string Hex(int rgb) => "#" + rgb.ToString("x6");
                var d = new Dictionary<string, string>
                {
                    ["back"] = Hex(t.Back), ["box"] = Hex(t.Box), ["border"] = Hex(t.Border), ["text"] = Hex(t.Text), ["muted"] = Hex(t.Muted),
                    ["chosen"] = Hex(t.Chosen), ["named"] = Hex(t.Named), ["badge"] = Hex(t.Badge), ["note"] = Hex(t.Note),
                };
                foreach (string k in new[] { "element", "list", "team", "reaction", "downtime" }) d["k-" + k] = Hex(t.Kind(k));
                foreach (var g in ModelMapExport.Groups(edges)) d["g-" + g] = Hex(t.Line(g));
                return d;
            }
            var data = new
            {
                title,
                light,
                w = ModelMap.Width,
                h = ModelMap.Height,
                themes = new { light = Theme(ModelMapTheme.Light), dark = Theme(ModelMapTheme.Dark) },
                groups = ModelMapExport.Groups(edges).Select(g => g.ToString()),
                uses = logic?.Uses("").Select(u => new { name = u.Name, unset = u.Unset, set = u.Writers.Select(Place), read = u.Readers.Select(Place) }),
                labels = logic?.Labels().Select(u => u.Name),
                nodes = nodes.Select(n => new
                {
                    x = R(n.At.x), y = R(n.At.y), name = n.Name, type = n.Type, kind = n.Kind, own = n.Own, checks = n.Checks,
                    label = ModelMapExport.Fit(n.Name, 12f, true, ModelMap.Width - (n.Own + n.Checks > 0 ? 30f : 14f)),
                    sub = ModelMapExport.Fit(n.Type, 10f, false, ModelMap.Width - 14f),
                    notes = n.Owner?.Notes ?? new List<string>(),
                    acting = n.Owner == null ? null : logic?.ActingOn(n.Owner).Select(Place),
                    decisions = (n.Owner == null ? new List<Logic.Decision>() : Own(n.Owner)).Select(d => new
                    {
                        site = d.Site, text = d.Sentence, settings = d.Settings, reads = d.Reads, writes = d.Writes, names = d.Links, problem = d.Problem,
                    }),
                }),
                edges = edges.Select(e => new
                {
                    a = index[e.From], b = index[e.To], g = SceneConnections.GroupOf(e.Kind).ToString(), flow = ModelMap.IsFlow(e),
                    p = map.Path(e, out _).Select(p => new[] { R(p.x), R(p.y) }),
                }),
            };
            // inside a script element only "</" could end it: a name of the model cannot
            string json = JsonConvert.SerializeObject(data).Replace("<", "\\u003c");
            return Template.Replace("@TITLE@", System.Net.WebUtility.HtmlEncode(title)).Replace("@DATA@", json);
        }

        private const string Template = @"<!DOCTYPE html>
<html lang='en'><head><meta charset='utf-8'><meta name='viewport' content='width=device-width,initial-scale=1'><title>@TITLE@</title>
<style>
*{box-sizing:border-box}
body{margin:0;height:100vh;display:flex;flex-direction:column;font:14px/1.45 Inter,'Segoe UI',Helvetica,Arial,sans-serif;background:var(--back);color:var(--text)}
header{display:flex;flex-wrap:wrap;gap:8px;align-items:center;padding:8px 12px;border-bottom:1px solid var(--border)}
h1{font-size:16px;margin:0 8px 0 0}
input,button,select{font:inherit;color:var(--text);background:var(--box);border:1px solid var(--border);border-radius:4px;padding:4px 9px}
button{cursor:pointer}button[aria-pressed=true]{border-color:var(--chosen);box-shadow:inset 0 0 0 1px var(--chosen)}
input{flex:1;min-width:140px}
:focus-visible{outline:2px solid var(--chosen);outline-offset:1px}
#count{min-width:64px;color:var(--muted)}
main{flex:1;display:flex;min-height:0}
#map{flex:1;min-width:0;touch-action:none;cursor:grab;user-select:none}
aside{width:320px;overflow:auto;padding:10px 14px;border-left:1px solid var(--border);overflow-wrap:anywhere}
@media(max-width:700px){main{flex-direction:column}aside{width:auto;height:40%;border-left:0;border-top:1px solid var(--border)}}
aside h2{font-size:15px;margin:12px 0 0}.m{color:var(--muted)}
.d{border-left:3px solid var(--border);padding:2px 0 2px 9px;margin:10px 0}
.p{margin:2px 0 6px 8px}.d.on{background:color-mix(in srgb,var(--named) 16%,transparent)}
.n{border-left:3px solid var(--note);padding-left:9px;margin:8px 0}
aside button{padding:1px 7px;margin:2px 4px 2px 0}
.legend span{display:inline-block;margin-right:12px}.legend i{display:inline-block;width:18px;height:3px;vertical-align:middle;margin-right:5px}
.e{fill:none;stroke-width:1.5}.helper{opacity:.35}.busy .e{opacity:.12}.e.on{opacity:1!important;stroke-width:2.5}
.b{cursor:pointer}.b rect.box{fill:var(--box);stroke:var(--border)}.b .t{fill:var(--text);font-size:12px;font-weight:600}.b .s{fill:var(--muted);font-size:10px}
.b.dim{opacity:.22}.b.named rect.box{stroke:var(--named);stroke-width:3}.b.on rect.box{stroke:var(--chosen);stroke-width:3}
.b.on,.b.named{opacity:1}
@media print{header,aside{display:none}}
</style></head><body>
<header><h1 id='title'></h1><input id='q' type='search' placeholder='A name, a type, a label… Enter: the next' aria-label='Search'><select id='where' aria-label='Where'><option>Anywhere<option>In names<option>What sets it<option>What reads it</select><select id='type' aria-label='Objects'></select><span id='count'></span>
<button id='near' aria-pressed='false'>Only neighbours</button><button id='fit'>Fit</button><button id='theme'></button></header>
<main><svg id='map' role='img' aria-label='The model as boxes and lines'><g id='all'></g></svg><aside id='info'></aside></main>
<script>
const D=@DATA@;
const $=i=>document.getElementById(i),S='http://www.w3.org/2000/svg',svg=$('map'),all=$('all'),info=$('info');
const make=(t,a,p,x)=>{const e=document.createElementNS(S,t);for(const k in a)e.setAttribute(k,a[k]);if(x!=null)e.textContent=x;p.append(e);return e};
const el=(t,p,x,c)=>{const e=document.createElement(t);if(x!=null)e.textContent=x;if(c)e.className=c;p.append(e);return e};
let light=D.light,chosen=-1,named=[],found=null,at=-1,open=-1,near=false,z=1,px=0,py=0;
$('title').textContent=D.title;
D.groups.forEach(g=>{const m=make('marker',{id:'m-'+g,viewBox:'0 0 8 8',refX:7,refY:4,markerWidth:8,markerHeight:8,markerUnits:'userSpaceOnUse',orient:'auto'},make('defs',{},svg));make('path',{d:'M0 0L8 4L0 8z',style:`fill:var(--g-${g})`},m)});
D.edges.sort((a,b)=>a.flow-b.flow).forEach(e=>e.el=make('polyline',{class:'e'+(e.flow?'':' helper'),points:e.p.join(' '),style:`stroke:var(--g-${e.g})`,'marker-end':`url(#m-${e.g})`},all));
D.nodes.forEach((n,i)=>{const g=n.el=make('g',{class:'b',transform:`translate(${n.x} ${n.y})`},all);
make('title',{},g,n.name+' ('+n.type+')');make('rect',{class:'box',width:D.w,height:D.h,rx:3},g);make('rect',{width:4,height:D.h,style:`fill:var(--k-${n.kind})`},g);
make('text',{class:'t',x:9,y:15},g,n.label);make('text',{class:'s',x:9,y:28},g,n.sub);
if(n.own+n.checks){make('rect',{x:D.w-16,y:3,width:13,height:13,style:`fill:var(--${n.checks?'note':'badge'})`},g);make('text',{x:D.w-9.5,y:13,'text-anchor':'middle','font-size':9,'font-weight':600,fill:n.checks?'#141414':'#fff'},g,n.checks?'!':n.own)}
n.hay=[n.name,n.type,...n.notes,...n.decisions.flatMap(d=>[d.text,...d.settings,...d.reads,...d.writes])].join('\n').toLowerCase()});
const theme=()=>{const t=D.themes[light?'light':'dark'];for(const k in t)document.documentElement.style.setProperty('--'+k,t[k]);$('theme').textContent=light?'Dark':'Light'};
const place=()=>all.setAttribute('transform',`translate(${px} ${py}) scale(${z})`);
const beside=()=>new Set([chosen,...D.edges.flatMap(e=>e.a==chosen?[e.b]:e.b==chosen?[e.a]:[])]);
const drawn=()=>near&&chosen>=0?beside():null;
const fit=()=>{const s=drawn(),l=D.nodes.filter((n,i)=>!s||s.has(i)),r=svg.getBoundingClientRect(),x=Math.min(...l.map(n=>n.x)),y=Math.min(...l.map(n=>n.y)),w=Math.max(...l.map(n=>n.x))+D.w-x,h=Math.max(...l.map(n=>n.y))+D.h-y;
z=Math.min(1.4,(r.width-40)/w,(r.height-40)/h);px=(r.width-w*z)/2-x*z;py=(r.height-h*z)/2-y*z;place()};
const paint=()=>{const s=drawn();all.setAttribute('class',chosen>=0||found?'busy':'');
D.nodes.forEach((n,i)=>{n.el.style.display=s&&!s.has(i)?'none':'';n.el.setAttribute('class','b'+(i==chosen?' on':named.includes(n.name)?' named':found&&!s&&!found.includes(i)?' dim':''))});
D.edges.forEach(e=>{e.el.style.display=s&&!(s.has(e.a)&&s.has(e.b))?'none':'';e.el.classList.toggle('on',chosen>=0&&(e.a==chosen||e.b==chosen))})};
const links=(p,what,names)=>{if(!names.length)return;const d=el('div',p,what+' ','m');names.forEach(t=>{const i=D.nodes.findIndex(n=>n.name==t);if(i<0)el('span',d,t+' ');else el('button',d,t).onclick=v=>{v.stopPropagation();choose(i,true)}})};
const uses=D.uses||[],labels=D.labels||[];
const places=(p,l)=>l.forEach(([name,i,d,t])=>{const r=el('div',p,null,'p');if(i>=0)el('button',r,name).onclick=()=>{choose(i,true,d)};else if(name)el('div',r,name);el('div',r,t,'m')});
const kinds=['element','list','team','reaction','downtime'];
{const s=$('type'),add=(p,t,v)=>{const o=el('option',p,t);o.value=v};add(s,'Any object','');kinds.forEach(k=>{if(D.nodes.some(n=>n.kind==k))add(s,k[0].toUpperCase()+k.slice(1)+'s','k:'+k)});
const g=el('optgroup',s);g.label='Type';[...new Set(D.nodes.filter(n=>n.kind=='element').map(n=>n.type))].sort().forEach(t=>add(g,t,'t:'+t))}
const tell=()=>{info.replaceChildren();const q=$('q').value.trim().toLowerCase(),w=$('where').selectedIndex;
if(q&&w!=1){const l=uses.filter(u=>u.name.toLowerCase().includes(q));l.slice(0,12).forEach(u=>{el('h2',info,u.name);
if(w!=3){el('div',info,u.set.length?'set by':u.unset,'m');places(info,u.set)}
if(w!=2&&u.read.length){el('div',info,'read by','m');places(info,u.read)}});if(l.length>12)el('p',info,'… and '+(l.length-12)+' more names: write more of it.','m')}
if(chosen<0){const c={};D.nodes.forEach(n=>c[n.kind]=(c[n.kind]||0)+1);el('p',info,Object.entries(c).map(([k,v])=>v+' '+k+(v>1?'s':'')).join(', '));
el('p',info,'Choose a box to read its decisions. A number on a box is how many it has of its own.','m');const l=el('p',info,null,'legend');D.groups.forEach(g=>{const s=el('span',l);el('i',s).style.background=`var(--g-${g})`;s.append(g)});
D.nodes.forEach(n=>n.notes.forEach(t=>el('div',info,t,'n')));
if(labels.length&&!q){const f=el('details',info);f.open=labels.length<=30;el('summary',f,'Item labels ('+labels.length+')');labels.forEach(t=>{const u=uses.find(x=>x.name==t),r=el('div',f);
el('button',r,t.slice(5)).onclick=()=>{$('q').value=t;search()};el('span',r,!u.set.length?'nothing seen sets it':!u.read.length?`set in ${u.set.length}, no decision reads it`:`set in ${u.set.length}, read in ${u.read.length}`,'m')})}return}
const n=D.nodes[chosen];el('h2',info,n.name);el('div',info,n.type,'m');n.notes.forEach(t=>el('div',info,t,'n'));if(!n.decisions.length)el('p',info,'Every decision of it is the default.');
n.decisions.forEach((d,k)=>{const b=el('div',info,null,k==open?'d on':'d');if(k==open)setTimeout(()=>b.scrollIntoView({block:'center'}));el('div',b,d.site,'m');el('div',b,d.text);if(d.problem)el('div',b,'It does not parse: '+d.problem,'n');
if(d.reads.length)el('div',b,'reads '+d.reads.join(', '),'m');if(d.writes.length)el('div',b,'writes '+d.writes.join(', '),'m');links(b,'names',d.names);b.title=d.settings.join('\n');
if(d.names.length){b.style.cursor='pointer';b.onclick=()=>{named=named==d.names?[]:d.names;paint()}}});
if(n.acting&&n.acting.length){el('h2',info,'What acts on it or names it');places(info,n.acting)}};
const choose=(i,show,d)=>{chosen=i;open=d==null?-1:d;named=open>=0?D.nodes[i].decisions[open].names:[];paint();tell();if(near)fit();else if(show&&i>=0){const n=D.nodes[i],r=svg.getBoundingClientRect(),x=(n.x+D.w/2)*z+px,y=(n.y+D.h/2)*z+py;if(z<.6||x<60||y<30||x>r.width-60||y>r.height-30){z=Math.max(z,.9);px=r.width/2-(n.x+D.w/2)*z;py=r.height/2-(n.y+D.h/2)*z;place()}}};
const search=()=>{const q=$('q').value.trim().toLowerCase(),w=$('where').selectedIndex,t=$('type').value,a=q||w||t,has=new Set();at=-1;
const from=k=>uses.forEach(u=>{if(u.name.toLowerCase().includes(q))u[k].forEach(p=>has.add(p[1]))});if(w==2||!w&&q)from('set');if(w==3||!w&&q)from('read');
found=a?D.nodes.flatMap((n,i)=>(!t||t=='k:'+n.kind||n.kind=='element'&&t=='t:'+n.type)&&(has.has(i)||!w&&n.hay.includes(q)||w==1&&(n.name+' '+n.type).toLowerCase().includes(q))?[i]:[]):null;
$('count').textContent=found?found.length+' found':'';paint();tell()};
$('q').oninput=$('where').onchange=$('type').onchange=search;
$('q').onkeydown=e=>{if(e.key=='Enter'&&found&&found.length){at=(at+1)%found.length;choose(found[at],true);$('count').textContent=(at+1)+' of '+found.length}};
$('near').onclick=()=>{near=!near;$('near').setAttribute('aria-pressed',near);paint();fit()};
$('fit').onclick=fit;$('theme').onclick=()=>{light=!light;theme()};
let last=null,moved=false;
svg.onpointerdown=e=>{last=[e.clientX,e.clientY];moved=false;svg.setPointerCapture(e.pointerId)};
svg.onpointermove=e=>{if(!last)return;const x=e.clientX-last[0],y=e.clientY-last[1];if(!moved&&Math.hypot(x,y)<4)return;moved=true;last=[e.clientX,e.clientY];px+=x;py+=y;place()};
svg.onpointerup=e=>{if(last&&!moved){const r=svg.getBoundingClientRect(),x=(e.clientX-r.left-px)/z,y=(e.clientY-r.top-py)/z,s=drawn();choose(D.nodes.findIndex((n,i)=>(!s||s.has(i))&&x>=n.x&&x<=n.x+D.w&&y>=n.y&&y<=n.y+D.h))}last=null};
svg.onpointercancel=()=>last=null;
svg.addEventListener('wheel',e=>{e.preventDefault();const r=svg.getBoundingClientRect(),x=e.clientX-r.left,y=e.clientY-r.top,t=Math.min(3,Math.max(.05,z*Math.exp(-e.deltaY*.0015)));px=x-(x-px)*t/z;py=y-(y-py)*t/z;z=t;place()},{passive:false});
addEventListener('resize',fit);theme();paint();tell();fit();
</script></body></html>
";
    }
}
