// Compare geometry across isolated editor sessions without transient resource IDs.
object WorldSignature( GameObject root )
{
    var rows = new List<string>();
    int cells = 0, placements = 0, passes = 0;
    foreach ( var r in root.GetComponentsInChildren<ModelRenderer>( true ) )
    {
        var parent = r.GameObject.Parent;
        if ( parent?.Name == "World" ) placements++;
        else if ( parent?.Name == "Aggregates" ) cells++;
        else if ( parent?.Parent?.Name == "Aggregates" ) passes++;
        else continue;
        rows.Add( $"{parent.Name}|{r.GameObject.Name}|{r.WorldPosition}|{r.WorldRotation}|{r.WorldScale}|{r.Materials.Count}|{r.Model.Bounds}" );
    }
    string Digest()
    {
        rows.Sort( StringComparer.Ordinal );
        ulong hash = 14695981039346656037UL;
        foreach ( var row in rows )
        {
            foreach ( char c in row ) hash = unchecked( (hash ^ c) * 1099511628211UL );
            hash = unchecked( (hash ^ 10UL) * 1099511628211UL );
        }
        rows.Clear();
        return hash.ToString( "X16" );
    }
    var digest = Digest();
    int entities = 0, outputs = 0, groups = 0;
    foreach ( var e in root.GetComponentsInChildren<Deadlock.DeadlockEntity>( true ) )
    {
        entities++;
        outputs += e.Outputs.Count;
        var keys = string.Join("|", e.KeyValues.OrderBy(k=>k.Key,StringComparer.Ordinal).Select(k=>$"{k.Key}={k.Value}"));
        var wires = string.Join("|", e.Outputs.Select(w=>$"{w.Output},{w.Target},{w.Input},{w.Parameter},{w.Delay:R},{w.TimesToFire}"));
        rows.Add($"{e.Classname}|{e.TargetName}|{keys}|{wires}");
    }
    var entityDigest = Digest();
    foreach ( var collider in root.GetComponentsInChildren<ModelCollider>( true ) )
    {
        if ( collider.GameObject.Parent?.Name != "Collision" ) continue;
        groups++;
        rows.Add($"{collider.GameObject.Name}|{collider.Static}|{collider.IsTrigger}|{collider.Model.PhysicsBounds}");
    }
    return new { cells, placements, passes, digest, entities, outputs, entityDigest, groups, collisionDigest = Digest() };
}
