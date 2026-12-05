using AutoHuntTrain.Core.Conducting;
using System.Text.Json;
using Xunit;

public class ConductorTests
{
    private static readonly ConductorContext Owner = new(true, 7, 10, 10, 100, 1, true);
    private static string Json(params object[] stops) => JsonSerializer.Serialize(new { schema = 1, worldId = 10, stops });
    private static object Scout(uint name = 1, uint territory = 100, int instance = 1, float x = 10, float y = 20)
        => new { nameId = name, territoryId = territory, instance, mapX = x, mapY = y };
    private static ConductorStop? Resolve(ConductorScout s) => s.NameId == 999 ? null
        : new(s.NameId, s.TerritoryId, s.Instance, s.MapX, s.MapY, s.MapX * 10, s.MapY * 10, $"Mark {s.NameId}", $"Zone {s.TerritoryId}");
    private static ConductorPlan Plan(string? json = null)
    {
        Assert.True(ConductorPlan.TryReview(json ?? Json(Scout(), Scout(2, x: 12)), id => id == 10, Resolve, out var p, out _));
        return p!;
    }
    private static ConductorProgress Started()
    {
        var p = new ConductorProgress(); Assert.True(p.Activate(Plan(), Owner, 100)); return p;
    }
    private static ConductorObservation Mark(ulong id = 44, uint hp = 100, uint name = 1, uint territory = 100, int instance = 1)
        => new(id, name, territory, instance, 100, 200, hp, hp == 0);

    [Theory]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{\"schema\":1,\"worldId\":10,\"stops\":[null]}")]
    [InlineData("{\"schema\":1,\"worldId\":10,\"stops\":[{\"nameId\":1,\"territoryId\":100,\"mapX\":10,\"mapY\":20}]}")]
    [InlineData("{\"schema\":1,\"worldId\":10,\"stops\":[{\"nameId\":1,\"territoryId\":100,\"instance\":1,\"mapX\":\"NaN\",\"mapY\":20}]}")]
    public void Incomplete_or_malformed_import_never_produces_a_plan(string json)
        => Assert.False(ConductorPlan.TryReview(json, _ => true, Resolve, out _, out _));

    [Fact] public void Import_does_not_accept_unknown_fields_or_commands()
        => Assert.False(ConductorPlan.TryReview("{\"schema\":1,\"worldId\":10,\"command\":\"/sh wrong\",\"stops\":[]}", _ => true, Resolve, out _, out _));

    [Theory]
    [InlineData(0U,100U,1,10F,20F)] [InlineData(1U,0U,1,10F,20F)]
    [InlineData(1U,100U,10,10F,20F)] [InlineData(1U,100U,-1,10F,20F)]
    [InlineData(1U,100U,1,0F,20F)] [InlineData(1U,100U,1,10F,101F)]
    [InlineData(999U,100U,1,10F,20F)]
    public void Invalid_source_name_instance_or_coordinates_fail_review(uint name, uint territory, int instance, float x, float y)
        => Assert.False(ConductorPlan.TryReview(Json(Scout(name, territory, instance, x, y)), _ => true, Resolve, out _, out _));

    [Fact] public void Duplicate_mark_in_same_instance_is_ambiguous_even_at_different_points()
    {
        Assert.False(ConductorPlan.TryReview(Json(Scout(), Scout(x: 15)), _ => true, Resolve, out _, out var why));
        Assert.Equal(ConductorRefusal.DuplicateStop, why);
        Assert.Equal(2, Plan(Json(Scout(), Scout(instance: 2))).Stops.Count);
    }

    [Fact] public void Unknown_world_empty_and_oversized_routes_have_no_authority()
    {
        Assert.False(ConductorPlan.TryReview(Json(Scout()), _ => false, Resolve, out _, out var why)); Assert.Equal(ConductorRefusal.UnknownWorld, why);
        Assert.False(ConductorPlan.TryReview(Json(), _ => true, Resolve, out _, out why)); Assert.Equal(ConductorRefusal.EmptyPlan, why);
        Assert.False(ConductorPlan.TryReview(Json(Enumerable.Range(1,145).Select(i => Scout((uint)i)).ToArray()), _ => true, Resolve, out _, out why)); Assert.Equal(ConductorRefusal.TooManyStops, why);
        Assert.False(ConductorPlan.TryReview(new string(' ',65537), _ => true, Resolve, out _, out _));
    }

    [Fact] public void Resolved_source_must_preserve_reviewed_exact_coordinates_and_identity()
        => Assert.False(ConductorPlan.TryReview(Json(Scout()), _ => true, s => Resolve(s)! with { NameId = 20 }, out _, out _));

    [Fact] public void New_review_cannot_change_an_already_frozen_execution_plan()
    {
        var p=Started(); var originalId=p.Plan!.Id;
        var changed=Plan(Json(Scout(3,territory:200)));
        Assert.NotEqual(originalId,changed.Id);
        Assert.False(p.Activate(changed,Owner,101));
        Assert.Equal(originalId,p.Plan.Id); Assert.Equal(1U,p.Current!.NameId);
        p.Observe(Owner,Mark(),true,102); Assert.True(p.Observe(Owner,Mark(hp:0),true,103));
        Assert.False(p.Observe(Owner,Mark(name:2),true,104)); Assert.True(p.Observe(Owner,Mark(name:2,hp:0),true,105));
        Assert.False(p.Active); Assert.Equal(ConductorRefusal.Completed,p.Refusal);
        Assert.False(p.Observe(Owner,Mark(hp:0),true,106));
    }

    [Fact] public void Frozen_route_preserves_groups_and_first_point_and_improves_straight_line_order()
    {
        var plan = Plan(Json(Scout(1,x:10), Scout(2,x:30), Scout(3,x:11), Scout(4,territory:200,x:20), Scout(5,instance:2,x:25)));
        Assert.Equal(new uint[] {1,3,2,4,5}, plan.Stops.Select(s => s.NameId));
        Assert.Equal(200, plan.EstimatedGroundDistance, 4);
        Assert.Contains("straight-line", ConductorPlan.RouteDescription);
        Assert.Throws<NotSupportedException>(() => ((IList<ConductorStop>)plan.Stops)[0] = plan.Stops[1]);
    }

    [Theory]
    [InlineData(false,7UL,10U,10U)] [InlineData(true,8UL,10U,10U)]
    [InlineData(true,7UL,11U,10U)] [InlineData(true,7UL,10U,11U)]
    public void Character_home_or_current_world_loss_revokes_the_active_plan(bool logged, ulong cid, uint home, uint world)
    {
        var p=Started(); Assert.False(p.Validate(Owner with {LoggedIn=logged,Character=cid,HomeWorld=home,World=world},101));
        Assert.False(p.Active); Assert.True(p.ReviewRequired); Assert.False(p.Validate(Owner,102));
    }

    [Fact] public void Lifetime_and_backwards_clock_revoke_instead_of_replaying()
    { var p=Started(); Assert.False(p.Validate(Owner,99)); Assert.True(p.ReviewRequired); p=Started(); Assert.False(p.Validate(Owner,100+3*60*60*1000L+1)); }

    [Fact] public void An_unknown_or_busy_character_cannot_activate()
    {
        var p=new ConductorProgress(); Assert.False(p.Activate(Plan(),Owner with {Character=0},0));
        Assert.False(p.Activate(Plan(),Owner with {Ready=false},0)); Assert.False(p.Activate(Plan(),Owner with {World=20},0));
    }

    [Fact] public void Only_exact_alive_then_zero_hp_object_advances_once()
    {
        var p=Started(); Assert.False(p.Observe(Owner,Mark(hp:0),true,101));
        Assert.False(p.Observe(Owner,Mark(),true,102)); Assert.False(p.Observe(Owner,Mark(id:55,hp:0),true,103));
        Assert.True(p.Observe(Owner,Mark(hp:0),true,104)); Assert.Equal(1,p.Index);
        Assert.False(p.Observe(Owner,Mark(hp:0),true,105)); Assert.Equal(1,p.Index);
    }

    [Fact] public void Missing_or_replaced_objects_do_not_become_death_receipts()
    {
        var p=Started(); p.Observe(Owner,Mark(),true,101); p.Observe(Owner,null,true,102);
        Assert.False(p.Observe(Owner,Mark(hp:0),true,103));
        p.Observe(Owner,Mark(),true,104); p.Observe(Owner,Mark(id:55),true,105);
        Assert.False(p.Observe(Owner,Mark(hp:0),true,106)); Assert.Equal(0,p.Index);
    }

    [Fact] public void Leaving_zone_instance_or_native_readiness_drops_observation_authority()
    {
        var p=Started(); p.Observe(Owner,Mark(),true,101);
        Assert.False(p.Observe(Owner with {Instance=2},Mark(hp:0),true,102));
        Assert.False(p.Observe(Owner,Mark(hp:0),true,103));
        p.Observe(Owner,Mark(),true,104); p.Observe(Owner with {Ready=false},null,true,105);
        Assert.False(p.Observe(Owner,Mark(hp:0),true,106));
        Assert.False(p.Next(Owner with {Territory=200},true,107));
    }

    [Fact] public void Disabled_auto_advance_and_inconsistent_death_state_never_advance()
    {
        var p=Started(); p.Observe(Owner,Mark(),true,101);
        Assert.False(p.Observe(Owner,Mark(hp:0),false,102));
        Assert.False(p.Observe(Owner,Mark() with {Dead=true},true,103));
        Assert.True(p.Next(Owner,false,104)); // Explicit manual skip is allowed and is not counted as a native receipt.
    }

    [Theory]
    [InlineData("/sh","Name\n/inject")]
    [InlineData("/sh","Name <flag>")]
    [InlineData("/invalid","Name")]
    [InlineData("/sh","/command")]
    public void Imported_or_manual_text_cannot_inject_chat_commands(string command,string name)
        => Assert.Null(ConductorRelayText.Build(command,name,1));

    [Fact] public void Relay_is_allowlisted_and_utf8_bounded()
    { Assert.Equal("/echo Mark <flag> i2",ConductorRelayText.Build("/echo","Mark",2)); Assert.Null(ConductorRelayText.Build("/sh",new string('界',200),1)); }

    [Fact] public void Manual_break_requires_original_session_identity_conductor_and_post_pause_flag()
    {
        var session=new object(); var lease=new ConductorManualBreak(session,Owner,"First Last",20,100);
        Assert.False(lease.CanResume(session,Owner,"First Last",20,true,99,200));
        Assert.False(lease.CanResume(session,Owner,"First Last",20,false,150,200));
        Assert.True(lease.CanResume(session,Owner,"First Last",20,true,150,200));
        Assert.False(lease.CanResume(new object(),Owner,"First Last",20,true,150,201));
        Assert.False(lease.CanResume(session,Owner,"First Last",20,true,150,202));
    }

    [Theory]
    [InlineData(false,7UL,10U)] [InlineData(true,8UL,10U)] [InlineData(true,7UL,11U)]
    public void Manual_break_cannot_adopt_a_different_character_world_or_logout(bool logged,ulong cid,uint world)
    { var s=new object(); var b=new ConductorManualBreak(s,Owner,"First Last",20,100); Assert.False(b.CanResume(s,Owner with{LoggedIn=logged,Character=cid,World=world},"First Last",20,true,150,200)); Assert.True(b.Revoked); }

    [Fact] public void Manual_break_consumes_once_before_unknown_resume_and_never_uses_an_old_flag()
    {
        var s=new object(); var b=new ConductorManualBreak(s,Owner,"First Last",20,100);
        Assert.False(b.CanResume(s,Owner,"First Last",20,true,150,120151));
        Assert.True(b.ConsumeResume(s,Owner,"First Last",20,true,150,200));
        Assert.False(b.ConsumeResume(s,Owner,"First Last",20,true,160,201));
        Assert.False(b.CanResume(s,Owner,"First Last",20,true,160,201));
    }

    [Fact] public void Missing_identity_or_conductor_never_authorizes_a_spending_break_resume()
    {
        var s=new object(); Assert.True(new ConductorManualBreak(s,Owner with {Character=0},"First Last",20,100).Revoked);
        Assert.True(new ConductorManualBreak(s,Owner,"",20,100).Revoked);
        Assert.True(new ConductorManualBreak(s,Owner,"First Last",0,100).Revoked);
    }

    [Fact] public void Refused_or_unknown_resume_retains_consumed_bookmark_and_cannot_fall_back()
    {
        var session=new object(); var bookmark=new ConductorManualBreak(session,Owner,"First Last",20,100);
        Assert.True(bookmark.ConsumeResume(session,Owner,"First Last",20,true,150,200));
        Assert.False(bookmark.CanReleaseAfterResume(session,true,false));
        Assert.False(bookmark.CanReleaseAfterResume(session,false,false));
        Assert.False(bookmark.CanReleaseAfterResume(new object(),false,true));
        Assert.False(bookmark.ConsumeResume(session,Owner,"First Last",20,true,160,201));
        Assert.True(bookmark.CanReleaseAfterResume(session,false,true));
        bookmark.Revoke(); Assert.False(bookmark.CanReleaseAfterResume(session,false,true));
    }
}
