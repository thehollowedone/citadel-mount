var mount = await Sandbox.Mounting.Directory.Mount( "citadel" );
if ( mount?.IsMounted != true ) return new { Ready = false };
var assembly = typeof( Deadlock.DeadlockHudLayer ).Assembly;
var layout = assembly.GetType( "Deadlock.DeadlockHudLayout" );
var style = assembly.GetType( "Deadlock.DeadlockHudStyle" );
if ( layout == null || style == null ) return new { Ready = true, Passed = false, reason = "missing DeadlockHudLayout/DeadlockHudStyle" };
var data = Deadlock.DeadlockHeroData.Load( "hero_atlas" );
if ( data?.Primary is null ) return new { Ready = true, Passed = false, reason = "hero data" };
var flags = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
// Every number the painter draws with is one of these stylesheet constants, and every rect is a DeadlockHudLayout
// function of the viewport, so the chrome's footprint is arithmetic on the layout, not a rendered frame.
float Constant( string name ) => Convert.ToSingle( style.GetField( name, flags )?.GetValue( null ) ?? 0f );
object Call( string name, params object[] args ) => layout.GetMethod( name, flags ).Invoke( null, args );
Rect RectOf( string name, params object[] args ) => (Rect)Call( name, args );
float Num( string name, params object[] args ) => Convert.ToSingle( Call( name, args ) );

float spread = data.Primary.Spread;
int capacity = data.Primary.Capacity;
var rows = new List<object>();
var errors = new List<string>();
foreach ( var viewport in new[] { new Vector2( 1280, 720 ), new Vector2( 1920, 1080 ), new Vector2( 3840, 2160 ) } )
{
    string size = $"{viewport.x:0}x{viewport.y:0}";
    float scale = Num( "Scale", viewport );
    if ( !(scale > 0) ) { errors.Add( $"{size}: no chrome scale" ); continue; }

    // The reticle and the stamina ring it carries, centred on the viewport.
    float gap = Constant( "CrosshairArcGap" ) + spread * Constant( "CrosshairSpreadScale" );
    float arm = (gap + Constant( "CrosshairArcLength" ) + Constant( "CrosshairArcBorder" )) * scale;
    float ring = (Constant( "StaminaArcDiameter" ) * .5f + Constant( "StaminaArcThickness" )) * scale;
    float marker = (Constant( "HitMarkerReach" ) + Constant( "HitMarkerLength" ) * .5f + Constant( "HitMarkerGlow" )) * scale;
    float reach = MathF.Max( arm, MathF.Max( ring, MathF.Max( marker, Constant( "CrosshairDotOutline" ) * scale ) ) );
    var centre = new Vector2( MathF.Floor( viewport.x * .5f ) + .5f, MathF.Floor( viewport.y * .5f ) + .5f );
    bool crosshair = centre.x - reach >= 0 && centre.y - reach >= 0 &&
        centre.x + reach <= viewport.x && centre.y + reach <= viewport.y &&
        Math.Abs( centre.x - viewport.x * .5f ) <= .5f && Math.Abs( centre.y - viewport.y * .5f ) <= .5f;

    // The stamina pips flow right of the health bar inside the turned vitals plate.
    var bars = RectOf( "Bars", viewport, scale );
    var plate = RectOf( "Vitals", viewport, scale );
    float pipRight = Constant( "HealthBarLeft" ) + Constant( "HealthBarWidth" ) + data.Stamina * Constant( "StaminaWidth" );
    bool pips = data.Stamina is > 0 and <= 7 && pipRight <= Constant( "VitalsWidth" ) &&
        plate.Left >= 0 && plate.Right <= viewport.x && plate.Top >= 0 && plate.Bottom <= viewport.y &&
        bars.Left >= 0 && bars.Top >= 0;

    // The clip: one 8x10 cell per round, centred under the reticle on its own row.
    float cell = Constant( "ClipCellWidth" ) * scale, cellHeight = Constant( "ClipCellHeight" ) * scale;
    float clipWidth = capacity * cell + (capacity - 1) * Constant( "ClipGap" ) * scale;
    float clipTop = viewport.y * .5f + Constant( "AmmoLabelOffset" ) * scale - cellHeight - 8 * scale;
    float clipLeft = viewport.x * .5f - clipWidth * .5f;
    bool clip = capacity > 0 && clipLeft >= 0 && clipLeft + clipWidth <= viewport.x && clipTop >= 0;

    // The four ability plates, slots two and three raised, on the cluster's centre.
    var plates = new Rect[4];
    for ( int i = 0; i < 4; ++i ) plates[i] = RectOf( "Plate", viewport, scale, i );
    bool row = plates.All( p => p.Left >= 0 && p.Top >= 0 && p.Right <= viewport.x && p.Bottom <= viewport.y ) &&
        plates.All( p => Math.Abs( p.Width - Constant( "AbilityPlate" ) * Constant( "AbilityScale" ) * scale ) <= .51f ) &&
        plates[1].Top < plates[0].Top && Math.Abs( plates[3].Top - plates[0].Top ) <= .01f;
    var cluster = RectOf( "Cluster", viewport, scale );
    row &= cluster.Left >= 0 && cluster.Right <= viewport.x && cluster.Bottom <= viewport.y;

    bool ok = crosshair && pips && clip && row;
    if ( !crosshair ) errors.Add( $"{size}: the reticle reaches {reach:0.#} past a {viewport} centre" );
    if ( !pips ) errors.Add( $"{size}: the {data.Stamina} stamina pips fill {pipRight} of the {Constant( "VitalsWidth" )} bar box" );
    if ( !clip ) errors.Add( $"{size}: the {capacity}-round clip spans {clipWidth:0.#} from {clipLeft:0.#}" );
    if ( !row ) errors.Add( $"{size}: the ability row leaves the viewport" );
    rows.Add( new { size, scale, reach, crosshair, pipRight, pips, clipWidth, clipLeft, clipTop, clip,
        row, plates = plates.Select( p => p.ToString() ).ToArray(), cluster = cluster.ToString() } );
}
return new { Ready = true, Passed = errors.Count == 0, errors, Rows = rows };
