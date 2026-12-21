// The hero HUD's numbers against the styles they were read from: each expectation below names the
// selector it comes from in Code/Deadlock/Hud/DeadlockHudStyle.cs. Pure reads through reflection, so
// this check holds without a scene or a hero.
var flags = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
var style = typeof( Deadlock.DeadlockHero ).Assembly.GetType( "Deadlock.DeadlockHudStyle" );
if ( style is null ) return new { Ready = false };

float F( string name ) => (float)style.GetField( name, flags ).GetValue( null );
int I( string name ) => (int)style.GetField( name, flags ).GetValue( null );
Color C( string name ) => (Color)style.GetField( name, flags ).GetValue( null );
float Call( string name, params object[] args ) => (float)style.GetMethod( name, flags ).Invoke( null, args );

var failures = new List<string>();
void Expect( string name, double actual, double expected )
{
    if ( Math.Abs( actual - expected ) > .0005 ) failures.Add( $"{name} = {actual}, want {expected}" );
}
void ExpectColor( string name, Color actual, Color expected )
{
    if ( Math.Abs( actual.r - expected.r ) > .0005 || Math.Abs( actual.g - expected.g ) > .0005 ||
        Math.Abs( actual.b - expected.b ) > .0005 || Math.Abs( actual.a - expected.a ) > .0005 )
        failures.Add( $"{name} = {actual}, want {expected}" );
}

// hud_health.vcss: .bars_container 135x310 rotateZ(-20deg); #health_bar 64x212 margin 4 0 1 1.
Expect( "VitalsWidth", F( "VitalsWidth" ), 135 );
Expect( "VitalsHeight", F( "VitalsHeight" ), 310 );
Expect( "VitalsRotation", F( "VitalsRotation" ), -20 );
// .bars_container margin-right 20 / margin-top 20, and the container's own ui-scale.
Expect( "VitalsRight", F( "VitalsRight" ), 20 );
Expect( "VitalsTop", F( "VitalsTop" ), 20 );
Expect( "ContainerScale", F( "ContainerScale" ), 1.2 );
Expect( "HudClampWidth", F( "HudClampWidth" ), 1920 );
Expect( "HealthBarWidth", F( "HealthBarWidth" ), 64 );
Expect( "HealthBarHeight", F( "HealthBarHeight" ), 212 );
Expect( "HealthBarTop", F( "HealthBarTop" ), 4 );
Expect( "HealthBarLeft", F( "HealthBarLeft" ), 1 );
// .progress_bar_current 24px bold / #max_health 14px semi-bold.
Expect( "HealthCurrentFont", F( "HealthCurrentFont" ), 24 );
Expect( "HealthMaxFont", F( "HealthMaxFont" ), 14 );
ExpectColor( "HealthBacker #333333ea", C( "HealthBacker" ), new Color( .2f, .2f, .2f, 234f / 255f ) );
ExpectColor( "HealthMaxNumber #ddddddaa", C( "HealthMaxNumber" ), new Color( 221f / 255f, 221f / 255f, 221f / 255f, 170f / 255f ) );
ExpectColor( "HealthNumberShadow #0c0c0cee", C( "HealthNumberShadow" ), new Color( 12f / 255f, 12f / 255f, 12f / 255f, 238f / 255f ) );
// #healthLines .line_large 3px at 0.7 / .line_small 30% wide.
Expect( "HealthLineHeight", F( "HealthLineHeight" ), 3 );
Expect( "HealthLineOpacity", F( "HealthLineOpacity" ), .7 );
Expect( "HealthSmallLine", F( "HealthSmallLine" ), .3 );
// #health_bar.healthLost .ProgressBarMiddle #cc340a over a 1s transition.
ExpectColor( "HealthDrain #cc340a", C( "HealthDrain" ), new Color( 204f / 255f, 52f / 255f, 10f / 255f ) );
Expect( "HealthDrainTime", F( "HealthDrainTime" ), 1 );
// #health_bar_frame wash #142304, .healthLow #cc340a.
ExpectColor( "HealthFrame #142304", C( "HealthFrame" ), new Color( 20f / 255f, 35f / 255f, 4f / 255f ) );
// .healthLow .progress_bar_current #FFE3DB; .healthLow .health_bar_line 'vibrate' 0.7s.
ExpectColor( "HealthLowNumber #FFE3DB", C( "HealthLowNumber" ), new Color( 1f, 227f / 255f, 219f / 255f ) );
Expect( "HealthVibratePeriod", F( "HealthVibratePeriod" ), .7 );
Expect( "HealthVibratePeak", F( "HealthVibratePeak" ), .1 );
// .small_progress_bar 10x75 margin-top 3.
Expect( "StaminaWidth", F( "StaminaWidth" ), 10 );
Expect( "StaminaHeight", F( "StaminaHeight" ), 75 );
Expect( "StaminaTop", F( "StaminaTop" ), 3 );

// ui-scale: #health_and_abilities_container 120%, #hud_signature 90% on top of it for the row.
Expect( "ChromeScale 1920x1080", Call( "ChromeScale", new Vector2( 1920, 1080 ) ), 1.2 );
Expect( "RowScale 1920x1080", Call( "ChromeScale", new Vector2( 1920, 1080 ) ) * F( "AbilityScale" ), 1.08 );

// hud_ability_icon.vcss / hud_abilities.vcss: .button_container 120x120 on a 110 pitch, slots 2 and 3
// raised 20; #AbilityImage 88x88 radius 5; .ability_key_container 24x18 at 14px on #dedede.
Expect( "AbilityPlate", F( "AbilityPlate" ), 120 );
Expect( "AbilityPitch", F( "AbilityPitch" ), 110 );
Expect( "AbilityRaise", F( "AbilityRaise" ), 20 );
Expect( "AbilityScale", F( "AbilityScale" ), .9 );
Expect( "AbilityIcon", F( "AbilityIcon" ), 88 );
Expect( "AbilityIconRadius", F( "AbilityIconRadius" ), 5 );
Expect( "AbilityKeyFont", F( "AbilityKeyFont" ), 14 );
Expect( "AbilityKeyWidth", F( "AbilityKeyWidth" ), 24 );
Expect( "AbilityKeyHeight", F( "AbilityKeyHeight" ), 18 );
ExpectColor( "AbilityKeyPlate #dedede", C( "AbilityKeyPlate" ), new Color( 222f / 255f, 222f / 255f, 222f / 255f ) );
ExpectColor( "AbilityKeyText offBlack&ee", C( "AbilityKeyText" ), new Color( 16f / 255f, 19f / 255f, 13f / 255f, 238f / 255f ) );
Expect( "AbilityKeyNotReady", F( "AbilityKeyNotReady" ), .2 );
// .cooling_down #cooldown_mask offBlack&ee at 0.90; .cooldown_timer 32px.
ExpectColor( "AbilityMask offBlack&ee", C( "AbilityMask" ), new Color( 16f / 255f, 19f / 255f, 13f / 255f, 238f / 255f ) );
Expect( "AbilityMaskOpacity", F( "AbilityMaskOpacity" ), .9 );
Expect( "AbilityCooldownFont", F( "AbilityCooldownFont" ), 32 );
Expect( "AbilityColdPlate", F( "AbilityColdPlate" ), .05 );
Expect( "AbilityColdImage", F( "AbilityColdImage" ), .6 );
// #charges_container 23px circle, gradient #527ebe to #40669f; #charges 18px.
Expect( "AbilityChargeBadge", F( "AbilityChargeBadge" ), 23 );
Expect( "AbilityChargeFont", F( "AbilityChargeFont" ), 18 );
ExpectColor( "AbilityChargeTop #527ebe", C( "AbilityChargeTop" ), new Color( 82f / 255f, 126f / 255f, 190f / 255f ) );
ExpectColor( "AbilityChargeBottom #40669f", C( "AbilityChargeBottom" ), new Color( 64f / 255f, 102f / 255f, 159f / 255f ) );
// AbilityCooldownEndChanged: 0.5s flare peaking at scale2d 1.3, spiritBrightColor&F0.
Expect( "AbilityFlashTime", F( "AbilityFlashTime" ), .5 );
Expect( "AbilityFlashPeak", F( "AbilityFlashPeak" ), 1.3 );

// hud_weapon_clip.vcss: 8x10 cells on the #00000027 backer at 0.8; #out_of_ammo_label 30px.
Expect( "ClipCellWidth", F( "ClipCellWidth" ), 8 );
Expect( "ClipCellHeight", F( "ClipCellHeight" ), 10 );
Expect( "ClipGap", F( "ClipGap" ), 5 );
Expect( "ClipOpacity", F( "ClipOpacity" ), .8 );
ExpectColor( "ClipBacker #00000027", C( "ClipBacker" ), new Color( 0, 0, 0, 39f / 255f ) );
Expect( "AmmoLabelFont", F( "AmmoLabelFont" ), 30 );
Expect( "AmmoLabelOffset", F( "AmmoLabelOffset" ), 200 );
ExpectColor( "AmmoPulseDark", C( "AmmoPulseDark" ), new Color( 219f / 255f, 0, 0 ) );
ExpectColor( "AmmoPulseLight", C( "AmmoPulseLight" ), new Color( 1f, 150f / 255f, 150f / 255f ) );

// The cooldown sweep: the mask's height is the remaining share, wiped from the icon's top.
Expect( "CooldownMask half", Call( "CooldownMask", 5f, 10f ), .5 );
Expect( "CooldownMask spent", Call( "CooldownMask", 0f, 10f ), 0 );
Expect( "CooldownMask overrun", Call( "CooldownMask", 15f, 10f ), 1 );
Expect( "CooldownMask no total", Call( "CooldownMask", 4f, 0f ), 0 );
// The clip: whole rounds, or the rounds a running reload has put back.
Expect( "ClipFill 3 of 12", Call( "ClipFill", 3, 12, 0f, 0f ), .25 );
Expect( "ClipFill mid reload", Call( "ClipFill", 3, 12, .5f, 2f ), .75 );
Expect( "ClipFill no clip", Call( "ClipFill", 0, 0, 0f, 0f ), 0 );
// Stamina: one bar per point, the point under the pool partly up.
Expect( "StaminaFill whole", Call( "StaminaFill", 2.5f, 1 ), 1 );
Expect( "StaminaFill part", Call( "StaminaFill", 2.5f, 2 ), .5 );
Expect( "StaminaFill empty", Call( "StaminaFill", 2.5f, 3 ), 0 );
// element_charges.vcss: .charge at 0.5 inside #charges_container at 0.8.
Expect( "StaminaArcOpacity", F( "StaminaArcOpacity" ), .4 );
// The ring's slices: one per point, separated by the ring's own thickness in arc length, and never
// overlapping however many points the hero carries.
foreach ( int points in new[] { 1, 2, 3, 4, 5, 6, 7 } )
{
    float sweep = Call( "StaminaSliceSweep", (float)points );
    float gap = (float)Math.PI / points - sweep;
    if ( !(sweep > 0) ) failures.Add( $"StaminaSliceSweep {points} points = {sweep}, want above 0" );
    if ( gap > 8f / 62.5f + .0005 ) failures.Add( $"StaminaSliceGap {points} points = {gap}, want at most the ring's thickness over its radius" );
    for ( int i = 0; i < points; i++ )
    {
        float start = Call( "StaminaSliceStart", (float)points, i );
        if ( start < -.0005 ) failures.Add( $"StaminaSliceStart {points}/{i} = {start}, want at or above 0" );
        if ( i > 0 && start < Call( "StaminaSliceStart", (float)points, i - 1 ) + sweep ) failures.Add( $"StaminaSliceStart {points}/{i} overlaps the slice before it" );
        if ( start + sweep > Math.PI + .0005 ) failures.Add( $"StaminaSliceStart {points}/{i} runs past the half turn" );
    }
}
// .ability_image: opacity 0.95 washed offBlack, offBlack&30 while not ready, white at 0.05 untrained.
Expect( "AbilityImageOpacity", F( "AbilityImageOpacity" ), .95 );
Expect( "AbilityNotReadyWash", F( "AbilityNotReadyWash" ), 48f / 255f );
Expect( "AbilityUntrainedOpacity", F( "AbilityUntrainedOpacity" ), .05 );
// The health bar's opacity-mask, measured off healthbar_backer_mask.vsvg: the left edge straight down at
// 1.01% to 97.6% of the height, the right edge from 99% to the 24.1% bottom tip.
Expect( "HealthMaskLeftAt top", Call( "HealthMaskLeftAt", 0f ), .0101 );
Expect( "HealthMaskLeftAt shoulder", Call( "HealthMaskLeftAt", .976f ), .0101 );
Expect( "HealthMaskLeftAt tip", Call( "HealthMaskLeftAt", 1f ), .241 );
Expect( "HealthMaskRightAt top", Call( "HealthMaskRightAt", 0f ), .99 );
Expect( "HealthMaskRightAt tip", Call( "HealthMaskRightAt", 1f ), .241 );
for ( float down = 0f; down <= 1f; down += .05f )
{
    float left = Call( "HealthMaskLeftAt", down ), right = Call( "HealthMaskRightAt", down );
    if ( !(left >= .0101 - .0005 && left <= .241 + .0005 && right >= .241 - .0005 && right <= .99 + .0005 && right > left) )
        failures.Add( $"health mask at {down} = {left}..{right}, want the wedge inside 1.01%..99% and never inverted" );
}
// The readiness flare: silent, full at its half-way peak, silent again at the end.
Expect( "ReadyFlash before", Call( "ReadyFlash", -.1f ), 0 );
Expect( "ReadyFlash peak", Call( "ReadyFlash", .25f ), 1 );
Expect( "ReadyFlash after", Call( "ReadyFlash", .5f ), 0 );

return new { Ready = true, Passed = failures.Count == 0, failures };
