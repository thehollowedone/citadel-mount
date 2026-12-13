var mount = await Sandbox.Mounting.Directory.Mount( "deadlock" );
if ( mount?.IsMounted != true ) return new { Ready = false };
var results = new List<object>();
// The standalone mount does not run the editor's component source generator.
// Every update hook needs its corresponding subscriber interface.
var hooks = new[] {
    ("OnUpdate", typeof(Sandbox.Internal.IUpdateSubscriber)),
    ("OnPreRender", typeof(Sandbox.Internal.IPreRenderSubscriber))
};
var flags = System.Reflection.BindingFlags.DeclaredOnly | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
var missing = mount.GetType().Assembly.GetTypes()
    .Where(t => typeof(Component).IsAssignableFrom(t))
    .SelectMany(t => hooks.Where(h => t.GetMethod(h.Item1,flags) != null && !h.Item2.IsAssignableFrom(t))
        .Select(h => t.Name+"."+h.Item1)).ToArray();
var passed = missing.Length == 0;
foreach ( var level in new[] { "dl_hideout", "dl_midtown" } )
{
    var scene = new Scene();
    try
    {
        using var scope = scene.Push();
        var map = new GameObject( true, "Sequence check" ).Components.Create<Deadlock.DeadlockMap>();
        map.MapName = level;
        map.SpawnHero = "";
        map.LoadMap();
        scene.GameTick( 1f / 60 );
        var errors = new List<string>();
        var helpers = new List<object>();
        int count = 0, seated = 0, reels = 0, pigeons = 0, perching = 0;
        var displayMotion = new Dictionary<string,int>();
        int hiddenDrafts = 0;
        bool hat = false;
        foreach ( var entity in scene.GetAllComponents<Deadlock.DeadlockEntity>().ToArray() )
        {
            var start = !string.IsNullOrWhiteSpace( entity.Get( "StartingAnim" ) );
            var expected = entity.Get( start ? "StartingAnim" : "IdleAnim" );
            if ( string.IsNullOrWhiteSpace( expected ) ) continue;
            count++;
            if ( expected == "button_punched_off" ) expected = "hideout_button_cooldowns_punched_off";
            var loop = entity.Get( start ? "StartingAnimationLoopMode" : "IdleAnimationLoopMode" ) == "ANIM_LOOP_MODE_LOOPING";
            var skin = entity.GameObject.GetComponent<SkinnedModelRenderer>();
            var label = $"{entity.Get("hammerUniqueId")} {expected}";
            if ( entity.Classname == "citadel_pregame_hero_draft_button" )
            {
                if ( entity.GameObject.GetComponent<ModelRenderer>(true).IsValid() ) errors.Add(label + " visible outside draft");
                else hiddenDrafts++;
                continue;
            }
            if ( !skin.IsValid() || skin.UseAnimGraph || skin.Sequence.Name != expected ||
                skin.Sequence.Looping != loop || !(skin.Sequence.Duration > 0) )
            {
                errors.Add( $"{label} got {skin?.Sequence.Name} loop={skin?.Sequence.Looping} seconds={skin?.Sequence.Duration}" );
                continue;
            }

            var bird = expected.StartsWith( "ghost_pigeon_anim_idle" );
            bool display = expected is "news_computer" or "hideout_reeltoreel_playback";
            if ( !display && !bird && expected != "lady_fancy_anim_sit" && expected != "projector_spin" && expected != "hideout_helper_idle" ) continue;
            var model = skin.SceneModel;
            model.Update( 1f / 60 );
            var before = Enumerable.Range( 0, skin.Model.BoneCount ).Select( i => model.GetBoneLocalTransform( i ) ).ToArray();
            if ( display )
            {
                // Sample the loop, including translation-only motion and intermittent keyframes.
                var moving = new HashSet<int>();
                for ( int sample = 1; sample < 16; sample++ )
                {
                    model.Update( skin.Sequence.Duration / 16f );
                    for ( int i = 0; i < before.Length; i++ )
                    {
                        var now = model.GetBoneLocalTransform( i );
                        if ( before[i].Position.Distance( now.Position ) > .001f ||
                            before[i].Rotation.Forward.Distance( now.Rotation.Forward ) > .0001f ||
                            before[i].Rotation.Up.Distance( now.Rotation.Up ) > .0001f ||
                            before[i].Scale.Distance( now.Scale ) > .0001f ) moving.Add( i );
                    }
                }
                if ( moving.Count == 0 || !displayMotion.TryAdd( expected, moving.Count ) )
                    errors.Add( $"{label} frozen or duplicated display" );
                continue;
            }
            for ( int i = 0; i < 15; i++ ) model.Update( 1f / 60 );
            var changed = Enumerable.Range( 0, before.Length ).Count( i => before[i].Rotation != model.GetBoneLocalTransform( i ).Rotation );
            if ( changed == 0 ) errors.Add( $"{label} stayed frozen" );
            if ( expected == "hideout_helper_idle" )
            {
                var id = entity.Get("hammerUniqueId");
                var random = skin.GameObject.GetComponent<Deadlock.DeadlockRandomCycle>().IsValid();
                if (random != (entity.Get("randomizecycle") == "1")) errors.Add(label + " cycle");
                if (id is not ("75807:808" or "75807:1092")) continue;
                var pos = id == "75807:808" ? new Vector3(10955.867f,-6155.181f,-250.710f) : new Vector3(11578.061f,-6206.069f,-314.519f);
                var rot = id == "75807:808" ? Rotation.From(6.98964f,15.86038f,-5.86323f) : Rotation.From(13.78086f,30.26625f,-5.18732f);
                var delta = pos.Distance(skin.WorldPosition);
                if (delta > .01f || rot.Forward.Distance(skin.WorldRotation.Forward) > .001f ||
                    rot.Up.Distance(skin.WorldRotation.Up) > .001f || skin.WorldScale.Distance(Vector3.One) > .001f)
                    errors.Add(label + " placement");
                var feet = skin.Model.Bones.AllBones.Select(b=>b.Name).Where(n=>n.ToLower().Contains("foot") || n.ToLower().Contains("toe")).ToArray();
                var samples = new List<float>();
                for (int frame=0; frame<32; frame++)
                {
                    model.Update(skin.Sequence.Duration/32f);
                    foreach (var foot in feet)
                        if (skin.TryGetBoneTransform(foot,out var pose)) samples.Add(pose.Position.z-pos.z);
                }
                helpers.Add(new {id,delta,random,changed,feet,min=samples.DefaultIfEmpty().Min(),max=samples.DefaultIfEmpty().Max(),samples=samples.Count});
            }
            else if ( expected == "lady_fancy_anim_sit" )
            {
                seated++;
                // A seated leg bends sharply at the knee. The bind pose is almost straight.
                if ( MathF.Abs( model.GetBoneLocalTransform( "calf_L" ).Rotation.w ) > 0.95f )
                    errors.Add( $"{label} has a straight knee" );
            }
            else if ( bird )
            {
                pigeons++;
                if ( expected == "ghost_pigeon_anim_idle_sitting_01" ) perching++;
                var follow = entity.GameObject.GetComponentInChildren<Deadlock.DeadlockMapAttachment>();
                if ( follow.IsValid() && follow.ParentRenderer == skin && follow.AttachmentName == "hat" )
                {
                    // Only the scene may drive the attachment. A direct call masks missing subscriber markers.
                    scene.GameTick( 0.000001f );
                    var first = follow.WorldPosition;
                    var aligned = skin.GetAttachment( "hat" ) is { } point &&
                        first.Distance( point.PointToWorld( new Vector3( 0, 0, -2 ) ) ) < 0.01f;
                    for ( int i = 0; i < 15; i++ ) model.Update( 1f / 60 );
                    scene.GameTick( 0.000001f );
                    hat = aligned && first.Distance( follow.WorldPosition ) > 0.001f &&
                        skin.GetAttachment( "hat" ) is { } next &&
                        follow.WorldPosition.Distance( next.PointToWorld( new Vector3( 0, 0, -2 ) ) ) < 0.01f;
                }
            }
            else reels = changed;
        }
        var ok = errors.Count == 0 && (level == "dl_hideout"
            ? count == 30 && seated == 1 && reels == 3 && pigeons == 3 && perching == 1 && hat
            : count == 40 && seated == 3 && hiddenDrafts == 2);
        var passes=scene.GetAllComponents<Deadlock.DeadlockAggregatePass>().ToArray();
        bool overrides=passes.Length>0 && passes.All(pass=>{
            var r=pass.GetComponent<ModelRenderer>();
            return r.Active && r.Materials.Count>0 && Enumerable.Range(0,r.Materials.Count).All(slot=>
                r.Materials.GetOverride(slot)?.GetFeature(pass.BloomLayer?"F_BLOOM_LAYER":"F_NPR_OUTLINE")==1);
        });
        ok &= overrides;
        if (level == "dl_hideout") ok &= helpers.Count == 2 && displayMotion.Count == 2;
        results.Add( new { level, count, hiddenDrafts, seated, reels, pigeons, perching, hat, helpers, displayMotion, errors, ok,passes=passes.Length,overrides } );
        passed &= ok;
    }
    finally { scene.Destroy(); }
}
return new { Ready = true, Passed = passed, missing, results };
