using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Fields = System.Collections.Generic.Dictionary<string,string>;

partial class Profile {
    // Only the requested node goes to the editor. Keep credentials out of Publish().
    public Fields EditorFields() {
        if(native!=null) return new Fields {{"json",new JavaScriptSerializer().Serialize(native)}};
        var suffix=" · "+protocol;
        var fields=new Fields(StringComparer.OrdinalIgnoreCase) {
            {"name",Label.EndsWith(suffix,StringComparison.Ordinal)?Label.Substring(0,Label.Length-suffix.Length):Label},
            {"protocol",protocol},{"address",Host},{"port",port.ToString()},
            {"credential",id},{"network",transport},{"security",security}
        };
        foreach(string key in query.AllKeys)
            if(key!=null && key!="type" && key!="network" && key!="security") fields["q:"+key]=query[key];
        return fields;
    }
    public bool HasCustomSettings {
        get { return native==null && (query["settings"]!=null || query[transport+"Settings"]!=null || query[security+"Settings"]!=null); }
    }
    public Dictionary<string,object> EditorOutbound(JavaScriptSerializer serializer) {
        var outbound=serializer.Deserialize<Dictionary<string,object>>(serializer.Serialize(Outbound(true,Host)));
        if(native==null) outbound["tag"]=EditorFields()["name"];
        return outbound;
    }
    // Manual entries remain readable by builds that only know the original Body format.
    public string ManualBody() {
        if(native!=null) return EditorFields()["json"];
        var options=new List<string>{"type="+Uri.EscapeDataString(transport),"security="+Uri.EscapeDataString(security)};
        foreach(string key in query.AllKeys)
            options.Add(Uri.EscapeDataString(key)+"="+Uri.EscapeDataString(query[key]??""));
        string host=Host.Contains(":")?"["+Host+"]":Host;
        return protocol+"://"+(id==""?"":Uri.EscapeDataString(id)+"@")+host+":"+port+"?"+
            String.Join("&",options)+"#"+Uri.EscapeDataString(EditorFields()["name"]);
    }
    public static Profile FromFields(Fields fields) {
        if(fields.ContainsKey("json")) {
            string raw=fields["json"].Trim();
            if(!raw.StartsWith("{")) throw new InvalidOperationException("Enter a single Xray outbound object.");
            var obj=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(raw);
            if(obj==null || obj.ContainsKey("outbounds") || obj.ContainsKey("inbounds") || !obj.ContainsKey("protocol"))
                throw new InvalidOperationException("Enter a single Xray outbound, without listeners or routing.");
            return Parse(raw).Single();
        }
        string host=fields["address"].Trim();
        if(host.StartsWith("[") && host.EndsWith("]")) host=host.Substring(1,host.Length-2);
        if(Uri.CheckHostName(host)==UriHostNameType.Unknown)
            throw new InvalidOperationException("Enter an IP address or domain without a scheme or port.");
        int number;
        if(!Int32.TryParse(fields["port"],out number) || number<1 || number>65535)
            throw new InvalidOperationException("Port must be between 1 and 65535.");
        string kind=fields["protocol"], credential=fields["credential"];
        var options=new NameValueCollection();
        foreach(var pair in fields.Where(p=>p.Key.StartsWith("q:"))) options[pair.Key.Substring(2)]=pair.Value;
        if(String.IsNullOrWhiteSpace(credential) && kind!="socks" && kind!="http" && options["settings"]==null)
            throw new InvalidOperationException("Enter the server credentials.");
        if(options["alpn"]!=null) options["alpn"]=String.Join(",",options["alpn"].Split(',').Select(s=>s.Trim()).Where(s=>s.Length>0));
        string name=fields["name"].Trim();
        return new Profile {Host=host,port=number,protocol=kind,id=credential,query=options,
            transport=Network(fields["network"]),security=fields["security"],
            Label=(name.Length==0?host:name)+" · "+kind};
    }
    // Removed options are tombstones. A refresh can still rotate unedited credentials.
    public Fields ChangesFrom(Profile original) {
        var old=original.EditorFields();
        var current=EditorFields();
        var changes=new Fields();
        foreach(string key in current.Keys.Union(old.Keys,StringComparer.OrdinalIgnoreCase)) {
            string before,after;
            old.TryGetValue(key,out before);
            current.TryGetValue(key,out after);
            if(before!=after) changes[key]=after;
        }
        return changes;
    }
    public Profile WithChanges(Fields changes) {
        var fields=EditorFields();
        foreach(var pair in changes) {
            if(pair.Value==null) fields.Remove(pair.Key);
            else fields[pair.Key]=pair.Value;
        }
        return FromFields(fields);
    }
}

partial class UnityEdge {
    internal class ServerEdit {
        public int Index {get;set;}
        public Fields Changes {get;set;}
    }
    internal partial class Subscription {
        public List<ServerEdit> Edits=new List<ServerEdit>();
        public bool Manual {get;set;}
        public Profile[] Originals() {
            return Profile.Parse(Body);
        }
        public Profile[] Load() {
            var nodes=Originals();
            foreach(var edit in Edits) nodes[edit.Index]=nodes[edit.Index].WithChanges(edit.Changes);
            return nodes;
        }
        public void CarryEdits(Subscription previous,Profile[] old,Profile[] nodes) {
            foreach(var edit in previous.Edits) {
                int next=Body==previous.Body?edit.Index:FindServer(nodes,old[edit.Index]);
                if(next<0 || Edits.Any(e=>e.Index==next) ||
                    (Body!=previous.Body && FindServer(old,nodes[next])!=edit.Index))
                    throw new InvalidOperationException("An edited server is missing or ambiguous. Refresh cancelled. Restore its original settings first.");
                Edits.Add(new ServerEdit {Index=next,Changes=edit.Changes});
            }
            foreach(var edit in Edits) nodes[edit.Index]=nodes[edit.Index].WithChanges(edit.Changes);
        }
    }

    Profile editing;
    void OpenServer(int index) {
        if(index<0 || index>=profiles.Length) throw new ArgumentException("Server no longer available.");
        editing=profiles[index];
        var fields=editing.EditorFields();
        bool custom=Engine=="xray" && editing.HasCustomSettings;
        if(custom) {
            // An embedded settings object would otherwise silently override the form.
            try {fields=new Fields {{"json",json.Serialize(editing.EditorOutbound(json))}};}
            catch {custom=false;}
        }
        Send(new {kind="serverEditor",index,fields,custom,edited=prefs.Items[prefs.Selected].Edits.Any(e=>e.Index==index)});
    }
    async Task SaveServer(Request r) {
        bool adding=r.action=="addServer",reset=r.action=="resetServer";
        int i=r.index;
        if(!adding && (i<0 || i>=profiles.Length || editing!=profiles[i]))
            throw new InvalidOperationException("The server list changed. Reopen the editor.");
        if(!adding && (mode==3 || (Locked && i==prefs.Server)))
            throw new InvalidOperationException("Disconnect the active server before editing it.");
        var sub=adding?null:prefs.Items[prefs.Selected];
        var original=adding?null:sub.Originals()[i];
        Profile next;
        string config;
        try {
            next=reset?original:Profile.FromFields(json.Deserialize<Fields>(r.value));
            config=next.Config(Engine=="xray",false,next.Host,10808);
        } catch(ArgumentException) {
            throw new InvalidOperationException("Check address, credentials, transport and JSON fields.");
        } catch(FormatException) {
            throw new InvalidOperationException("Check the numeric values and JSON format.");
        }
        await ValidateConfig(next,config,null);
        if(adding) {
            string body=next.ManualBody();
            var manual=new Subscription {Name=next.Label,Source=body,Body=body,Manual=true};
            var added=manual.Load();
            int selected=prefs.Selected,server=prefs.Server;
            prefs.Items.Add(manual);
            if(mode<0 && !Locked) {prefs.Selected=prefs.Items.Count-1;prefs.Server=0;}
            try {Save();}
            catch {prefs.Items.Remove(manual);prefs.Selected=selected;prefs.Server=server;throw;}
            if(prefs.Selected==prefs.Items.Count-1) profiles=added;
        } else {
            var old=sub.Edits;
            var changes=next.ChangesFrom(original);
            sub.Edits=old.Where(e=>e.Index!=i).ToList();
            if(changes.Count>0) sub.Edits.Add(new ServerEdit {Index=i,Changes=changes});
            int reconnect=i==prefs.Server?mode:-1;
            var before=profiles;
            profiles=(Profile[])profiles.Clone();
            profiles[i]=next;
            Exception failure=null;
            try {
                if(reconnect>=0) await Switch(reconnect);
                Save();
            } catch(Exception ex) {failure=ex;}
            if(failure!=null) {
                profiles=before;
                sub.Edits=old;
                if(reconnect>=0) await Switch(reconnect);
                throw new InvalidOperationException("Could not apply changes. Previous settings restored.",failure);
            }
        }
        gameResults=null;
        editing=null;
        status=adding?"Server added to Subscriptions":reset?"Original server restored":"Server saved";
        Send(new {kind="serverSaved",index=adding?-1:i});
    }
}
