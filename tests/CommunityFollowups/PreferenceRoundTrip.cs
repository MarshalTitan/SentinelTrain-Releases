using Xunit;
using System.Text.Json;
using JsonConvert = Newtonsoft.Json.JsonConvert;

namespace Integration;

// Projection and restore callbacks extracted from release sources.
// Stubs isolate state and persistence so no game installation or account data is needed.
public sealed class PreferenceRoundTrip
{
    private sealed class Settings
    {
        public Settings Configuration=>this;
        public Settings Player=>this;
        public ulong ContentId=1;
        public bool Tracker=true;
        public bool AutoShowOnLogin=true;
        public bool DragWindowFromAnywhere=false;
        public int HistoryDays=7;
        public int Saves=0;
        public void Save()=>Saves++;
    }

    // S Rank Sentinel 0.8.3.0
    private readonly Settings config=new();
    private string SaveHistory()=>System.Text.Json.JsonSerializer.Serialize(new { config.HistoryDays });
    private bool ApplyHistory(string json,bool apply)
    {
        try
        {
            using var doc=JsonDocument.Parse(json);
            var root=doc.RootElement;
            if (root.EnumerateObject().Count()!=1 || !root.TryGetProperty("HistoryDays",out var d) ||
                !d.TryGetInt32(out var days) || days is not (7 or 14 or 30)) return false;
            if (apply) {config.HistoryDays=days;config.Save();}
            return true;
        }
        catch { return false; }
    }

    // Train 0.1.0.24
    private readonly Settings owner=new();
    private string SaveTrain()=>System.Text.Json.JsonSerializer.Serialize(new {owner.Configuration.AutoShowOnLogin,owner.Configuration.DragWindowFromAnywhere});
    private bool RestoreDisplay(string json,bool apply)
    {
        try
        {
            using var doc=System.Text.Json.JsonDocument.Parse(json);
            var root=doc.RootElement;
            if (root.EnumerateObject().Count()!=2) return false;
            var autoShow=root.GetProperty("AutoShowOnLogin").GetBoolean();
            var drag=root.GetProperty("DragWindowFromAnywhere").GetBoolean();
            if (apply)
            {
                owner.Configuration.AutoShowOnLogin=autoShow;
                owner.Configuration.DragWindowFromAnywhere=drag;
                owner.Configuration.Save();
            }
            return true;
        }
        catch { return false; }
    }

    // Azure 0.2.0.0
    private sealed class AzureProjection
    {
        internal Settings services=new();
        internal Settings character=new();
        internal bool fresh=true, running=false;
        internal ulong owner=1;
        private void Changed()=>character.Save();
    internal string ExportDisplay()=>fresh && owner!=0 && services.Player.ContentId==owner
        ?JsonConvert.SerializeObject(new { character.Tracker }):"";
    internal bool RestoreDisplay(string json,bool apply)
    {
        if (!fresh || owner==0 || services.Player.ContentId!=owner || running || json.Length>256) return false;
        try
        {
            var doc=Newtonsoft.Json.Linq.JObject.Parse(json);
            if (doc.Count!=1 || doc["Tracker"]?.Type!=Newtonsoft.Json.Linq.JTokenType.Boolean) return false;
            if (apply) { character.Tracker=(bool)doc["Tracker"]!; Changed(); }
            return true;
        }
        catch { return false; }
    }
    }

    [Fact]
    public void RankOnlyPermitsKnownPeriods()
    {
        var before=SaveHistory();
        Assert.Equal("""{"HistoryDays":7}""",before);
        foreach(var invalid in new [] { "[]","null","{}", """{"HistoryDays":0}""", """{"HistoryDays":7,"Enabled":true}""", """{"HistoryDays":"14"}""" })
            Assert.False(ApplyHistory(invalid,true));
        Assert.True(ApplyHistory("""{"HistoryDays":14}""",false));
        Assert.Equal(0,config.Saves);
        Assert.True(ApplyHistory("""{"HistoryDays":14}""",true));
        Assert.Equal(14,config.HistoryDays);
        Assert.True(ApplyHistory(before,true));
        Assert.Equal(7,config.HistoryDays);
        Assert.Equal(2,config.Saves);
    }
    [Fact]
    public void TrainOnlyPermitsTwoBooleans()
    {
        var before=SaveTrain();
        Assert.Equal("""{"AutoShowOnLogin":true,"DragWindowFromAnywhere":false}""",before);
        foreach(var invalid in new [] {"null","{}", """{"AutoShowOnLogin":true,"Unknown":false}""", """{"AutoShowOnLogin":1,"DragWindowFromAnywhere":true}"""})
            Assert.False(RestoreDisplay(invalid,true));
        var changed="""{"AutoShowOnLogin":false,"DragWindowFromAnywhere":true}""";
        Assert.True(RestoreDisplay(changed,false));
        Assert.Equal(0,owner.Saves);
        Assert.Equal(before,SaveTrain());
        Assert.True(RestoreDisplay(changed,true));
        Assert.True(owner.DragWindowFromAnywhere);
        Assert.False(owner.AutoShowOnLogin);
        Assert.True(RestoreDisplay(before,true));
        Assert.Equal(before,SaveTrain());
        Assert.Equal(2,owner.Saves);
    }

    [Fact]
    public void AzureIsCharacterScopedAndIdleOnly()
    {
        var a=new AzureProjection();
        var before=a.ExportDisplay();
        Assert.Equal("""{"Tracker":true}""",before);
        foreach(var invalid in new [] {"null","{}", """{"Tracker":1}""", """{"Tracker":true,"AutoEquip":true}"""})
            Assert.False(a.RestoreDisplay(invalid,true));
        var changed="""{"Tracker":false}""";
        Assert.True(a.RestoreDisplay(changed,false));
        Assert.True(a.character.Tracker);
        a.running=true;
        Assert.False(a.RestoreDisplay(changed,true));
        a.running=false;
        a.services.ContentId=2;
        Assert.Empty(a.ExportDisplay());
        Assert.False(a.RestoreDisplay(changed,true));
        a.services.ContentId=1;
        Assert.Equal(0,a.character.Saves);
        Assert.True(a.RestoreDisplay(changed,true));
        Assert.False(a.character.Tracker);
        Assert.True(a.RestoreDisplay(before,true));
        Assert.Equal(2,a.character.Saves);
    }
}
