using System;
using System.Collections.Generic;
using Sandbox.Rendering;

namespace Deadlock;

/// <summary>
/// The authored HUD chrome values, read out of Deadlock's compiled panorama styles
/// (citadel_base_styles, citadel_hud_top_bar, hud_health, hud_gold_and_ap_container,
/// hud_ability_icon, hud_weapon_clip, hud_shields, citadel_hud_player_level, hud_modifiers,
/// hud_modifiers_icon, hud_objective_health, hud_screen_effects_scope,
/// hud_unit_indicators_v2) with the mount's own resource readers. Each constant names its
/// selector. Authored pixels: the game's #health_and_abilities_container runs at ui-scale 120% and
/// #hud_signature at 90%, which is what <see cref="ChromeScale"/> and <see cref="AbilityScale"/> are.
/// </summary>
internal static class DeadlockHudStyle
{
	// citadel_base_styles @defines.
	internal static readonly Color OffWhite = new( 1f, .937f, .843f ); // #FFEFD7
	internal static readonly Color OffBlack = new( .063f, .075f, .051f ); // #10130D
	internal static readonly Color Shard = new( .6f, 1f, .839f ); // #99FFD6
	internal static readonly Color Gold = new( 1f, .929f, .475f ); // #FFED79
	internal static readonly Color Enemy = new( 1f, .253f, .051f ); // #FF410D
	internal static readonly Color Spirit = new( 206f / 255f, 144f / 255f, 1f ); // spiritBrightColor #CE90FF
	internal static readonly Color KeybindPlate = new( 232f / 255f, 228f / 255f, 234f / 255f ); // keybindBGColor #e8e4ea
	// unit_status_v2 @defines, the team tints the mount's other HUD already uses.
	internal static readonly Color Team1 = new( .906f, .714f, .349f ); // #E7B659
	internal static readonly Color Team2 = new( .357f, .475f, .902f ); // #5B79E6

	// citadel_hud_top_bar: .GameClock background-color #00000090, and the TimeLow/TimeCritical
	// pulse keyframes the clock panel swaps between.
	internal static readonly Color ClockBackground = new( 0, 0, 0, 144f / 255f );
	internal static readonly Color TimeLowPulse = new( .922f, .788f, .204f, 144f / 255f ); // #ebc93490
	internal static readonly Color TimeCriticalFrom = new( .42f, .043f, .043f, 144f / 255f ); // #6b0b0b90
	internal static readonly Color TimeCriticalPulse = new( 1f, .059f, .059f, 144f / 255f ); // #ff0f0f90

	// hud_health.vcss: .bars_container 135x310 transform rotateZ(-20deg), margin-right 20,
	// margin-top 20; #health_bar 64x212 margin 4 0 1 1, background-color #333333ea.
	// #current_health 24px bold #ffffff, text-shadow 1px 1px 0px #0c0c0cee; #max_health 14px
	// semi-bold #ddddddaa with 2px left and 8px right margin.
	internal const float VitalsWidth = 135, VitalsHeight = 310, VitalsRotation = -20;
	// .bars_container is right-aligned in the cluster with margin-right 20, and starts 20 below its
	// top — that pair is what DeadlockHudLayout places the box with.
	internal const float VitalsRight = 20, VitalsTop = 20;
	// #health_and_abilities_container ui-scale, the one scale the whole cluster draws at.
	internal const float ContainerScale = 1.2f;
	// .AspectRatio21x9_clampwidth .clamp_width: the gameplay HUD is clamped to 1920 wide and centered,
	// so the stylesheet's margins are authored against that width.
	internal const float HudClampWidth = 1920;
	internal const float HealthBarLeft = 1, HealthBarTop = 4, HealthBarWidth = 64, HealthBarHeight = 212;
	internal static readonly Color HealthBacker = new( .2f, .2f, .2f, 234f / 255f ); // #333333ea
	internal const float HealthCurrentFont = 24, HealthMaxFont = 14;
	internal static readonly Color HealthMaxNumber = new( 221f / 255f, 221f / 255f, 221f / 255f, 170f / 255f ); // #ddddddaa
	internal static readonly Color HealthNumberShadow = new( 12f / 255f, 12f / 255f, 12f / 255f, 238f / 255f ); // #0c0c0cee

	// #healthLines .line_large: 3px tall, full width, offBlack at 0.7; .line_small: 3px, 30% width.
	internal const float HealthLineHeight = 3, HealthSmallLine = .3f;
	internal const float HealthLineOpacity = .7f;

	// #health_bar.healthLost .ProgressBarMiddle: #cc340a with a 1s background-color transition — the
	// drained slice that darkens behind the bar before it settles.
	internal static readonly Color HealthDrain = new( 204f / 255f, 52f / 255f, 10f / 255f ); // #cc340a
	internal const float HealthDrainTime = 1f;

	// #health_bar_frame: 68x220 wash-color #142304, .healthLow #cc340a. The frame is the game's own vector,
	// drawn from panorama/images/hud/healthbar/healthbar_frame_with_regen.vsvg over the bar's 64x212.
	internal static readonly Color HealthFrame = new( 20f / 255f, 35f / 255f, 4f / 255f ); // #142304
	internal const float HealthFrameWidth = 68, HealthFrameHeight = 220;

	// .healthLow .progress_bar_current: #FFE3DB with text-shadow 0px 0px 5px colorEnemy;
	// .healthLow .health_bar_line runs the 'vibrate' keyframes for 0.7s, shaking the lines to 1.1 and
	// back. The low threshold itself is script-driven, not in the stylesheet.
	internal static readonly Color HealthLowNumber = new( 1f, 227f / 255f, 219f / 255f ); // #FFE3DB
	internal const float HealthVibratePeriod = .7f, HealthVibratePeak = .1f;
	internal const float LowFraction = .3f, HealthLowPulsePeriod = 2f;

	// .small_progress_bar: 10x75, margin-top 3 — one bar per stamina point, flowed right of the
	// health bar with no gap. The bar declares no colour of its own, so it takes the pair's backer
	// and the health fill's offWhite.
	internal const float StaminaWidth = 10, StaminaHeight = 75, StaminaTop = 3;

	// hud_ability_icon.vcss: .button_container 120x120 margin 0 -5px (110 pitch);
	// #slot_signature_2/#slot_signature_3 #button_container margin-bottom 20; #AbilityImage 88x88
	// radius 5; .ability_bg washed keybindBGColor over ability_frame_passive_0_psd.vtex;
	// .ability_key_container 14px, radius 2, margin-bottom 5; .ability_key 14px bold offBlack&ee.
	internal const float AbilityPlate = 120, AbilityPitch = 110, AbilityRaise = 20, AbilityScale = .9f;
	internal const float AbilityIcon = 88, AbilityIconRadius = 5;
	internal const float AbilityKeyFont = 14, AbilityKeyWidth = 24, AbilityKeyHeight = 18;
	internal const float AbilityKeyRadius = 2, AbilityKeyBottom = 5;
	internal static readonly Color AbilityKeyPlate = new( 222f / 255f, 222f / 255f, 222f / 255f ); // wash-color #dedede
	internal static readonly Color AbilityKeyText = new( 16f / 255f, 19f / 255f, 13f / 255f, 238f / 255f ); // offBlack&ee
	internal const float AbilityKeyNotReady = .2f; // .ability_not_ready .ability_key_container

	// .cooling_down #cooldown_mask: the icon's full 88x88, background-color offBlack&ee at opacity
	// 0.90, its height the remaining share of the cooldown from the icon's top; .cooldown_timer
	// 32px bold offWhite with a 6.0 offBlack spread. .ability_not_ready .ability_bg drops to 0.05,
	// .cooling_down .ability_image to 0.6 washed offBlack.
	internal static readonly Color AbilityMask = new( 16f / 255f, 19f / 255f, 13f / 255f, 238f / 255f );
	internal const float AbilityMaskOpacity = .9f, AbilityColdPlate = .05f, AbilityColdImage = .6f;

	// .ability_image at opacity 0.95 washed offBlack; .ability_not_ready washes offBlack&30 and
	// .not_trained white at 0.05. The art itself is a white glyph, so the wash is what makes it read.
	internal const float AbilityImageOpacity = .95f, AbilityNotReadyWash = 48f / 255f, AbilityUntrainedOpacity = .05f;
	internal const float AbilityCooldownFont = 32, AbilityCooldownSpread = 3;

	// #charges_container 23x23 circle, gradient #527ebe to #40669f, .cooling_down wash grey;
	// #charges 18px bold offWhite with a 4.0 offBlack&90 spread.
	internal const float AbilityChargeBadge = 23, AbilityChargeFont = 18;
	internal static readonly Color AbilityChargeTop = new( 82f / 255f, 126f / 255f, 190f / 255f ); // #527ebe
	internal static readonly Color AbilityChargeBottom = new( 64f / 255f, 102f / 255f, 159f / 255f ); // #40669f

	// AbilityCooldownEndChanged: .ability_bg flares to spiritBrightColor&F0 over 0.5s, peaking at
	// pre-transform-scale2d 1.3 half way through.
	internal static readonly Color AbilityReadyFlash = Spirit.WithAlpha( 240f / 255f );
	internal const float AbilityFlashTime = .5f, AbilityFlashPeak = 1.3f;

	// hud_ability_icon.vcss: .ability_bg's frame is per tier - ability_frame_passive_0 through _3, tier 0
	// being an ability's first rank. CitadelAbilityIcon.Tier0.not_trained drops that plate to 0.1 and
	// desaturates it, and .not_trained .ability_image leaves the icon at 53% of its height, grey.
	internal const float AbilityUntrainedPlate = .1f, AbilityUntrainedImage = .53f;
	internal static readonly Color AbilityUntrainedWash = new( 0, 0, 0, 170f / 255f ); // #000000aa
	// #ReadOnlyPipsContainer: 12x3 pips at radius 3 stacked up in the plate's 3px top margin, a 1px gap
	// above and below each; .readOnlyPip is black and .readOnlyPip.upgraded washes deadlockGreen.
	internal const float AbilityPipWidth = 12, AbilityPipHeight = 3, AbilityPipGap = 1, AbilityPipBottom = 3;
	internal static readonly Color AbilityPipReached = new( 105f / 255f, 231f / 255f, 153f / 255f ); // deadlockGreen #69e799
	internal static readonly Color AbilityPipLocked = Color.Black;
	// .ability_upgrade_available .ability_bg runs IconClickable once a second: a wash to deadlockGreen and
	// a 1.03 scale at the halfway point, back to nothing at either end.
	internal static readonly Color AbilityTrainable = new( 105f / 255f, 231f / 255f, 153f / 255f );
	internal const float AbilityTrainableTime = 1f, AbilityTrainablePeak = 1.03f;

	// hud_ability_resource.vcss: #ability_resource_progress 440x25 inside #ability_resource, a .resource_container
	// 330x20 on a 2px #00000030 border at radius 50px over black, the whole at 0.7; #type_label's 16px semi-bold
	// uppercased at 0.7 with a 3px #00000090 shadow; #resource_available_visible's count at 16px in copperFlat.
	internal const float PoolWidth = 330, PoolHeight = 20, PoolBorderWidth = 2, PoolGap = 6;
	internal const float PoolLabelFont = 16, PoolLabelOpacity = .7f, PoolLabelShadow = 3, PoolCountFont = 16;
	internal const float PoolCountInset = 10, PoolOpacity = .7f;
	internal static readonly Color PoolBorder = new( 0, 0, 0, 48f / 255f ); // #00000030
	internal static readonly Color PoolBacker = Color.Black; // ProgressBar's #000000
	internal static readonly Color PoolFill = new( 217f / 255f, 243f / 255f, 52f / 255f ); // necroColor #D9F334
	internal static readonly Color PoolCount = new( 174f / 255f, 170f / 255f, 148f / 255f ); // copperFlat #aeaa94

	// The ability tooltip, from citadel_tooltip_ability_details.vcss and citadel_ability_details_panel.vcss: 560 wide
	// on 10 padding, the 36px name and the 25px block level washed armorColor, the offWhite&08 property strip, the
	// 18px silvered body at 130% line height, 16px tier lines, and #BottomHeader's 14px key hint.
	internal const float TooltipWidth = 560, TooltipPadding = 10;
	internal const float TooltipNameFont = 36, TooltipNameGap = 10, TooltipLevelFont = 25;
	internal const float TooltipBodyFont = 18, TooltipBodyLine = 1.3f, TooltipBlockGap = 5;
	internal const float TooltipPropertyNameFont = 17, TooltipTierFont = 16;
	internal const float TooltipHintFont = 14, TooltipHintPadY = 10;
	internal static readonly Color TooltipSilver = new( 198f / 255f, 198f / 255f, 198f / 255f ); // silvered #C6C6C6
	internal static readonly Color TooltipLevel = new( 0f, 1f, 153f / 255f ); // .AbilityLevel wash-color armorColor #00FF99

	// hud_shields.vcss + hud_health_container.vcss: CitadelHudShieldsContainer 70x120 at margin-top 175
	// and horizontal-align right inside the vitals box; .RadialClipProgress 45x45 at radius 25 with a
	// 3px border, .RadialClipBackground #0F2100; the tech ring keeps a 20px right margin alone and
	// drops 45px under the bullet ring with the margin gone when both are up. .ShieldIcon 21x23 washed
	// the ring's own colour at 0.7; .ShieldsCurrentValue 14px bold bottom-right, margin-bottom 4, on a
	// 3px offBlack spread. .BulletShieldEmpty / .TechShieldEmpty: container 0.5, icon unwashed,
	// value #cc340a.
	internal const float ShieldsWidth = 70, ShieldsHeight = 120, ShieldsTop = 175;
	internal const float ShieldRingDiameter = 45, ShieldRingBorder = 3;
	internal const float ShieldTechMargin = 20, ShieldTechStack = 45;
	internal const float ShieldIconWidth = 21, ShieldIconHeight = 23, ShieldIconOpacity = .7f;
	internal const float ShieldValueFont = 14, ShieldValueShadow = 3, ShieldValueBottom = 4;
	internal const float ShieldEmptyOpacity = .5f;
	internal static readonly Color ShieldRingBacker = new( 15f / 255f, 33f / 255f, 0f ); // #0F2100
	internal static readonly Color Courage = new( 236f / 255f, 151f / 255f, 25f / 255f ); // courageBrightColor #EC9719

	// citadel_hud_player_level.vcss: CitadelPlayerLevel 60x60 inside #PlayerLevelContainer (max-width
	// 200, left-aligned, 85 tall, flow down) of the souls container; #SoulsFrame is the spirit jar's
	// frame art, #SoulsFill its 52x51 fill at margin 4 5, bottom-anchored, at 0.4 opacity;
	// #PlayerLevelNumber 28px with 5px top and left margins behind a 6 and a 10px black glow.
	// #LevelAmount rides 38 from the jar's top and 35 from the column's right with a 35x20
	// #ffffff30 #HeroLevelIcon and its 14px count.
	internal const float PlayerLevelSize = 60, PlayerLevelColumn = 200;
	internal const float SoulsFillWidth = 52, SoulsFillHeight = 51, SoulsFillTop = 4;
	internal const float SoulsFillOpacity = .4f;
	internal const float LevelNumberFont = 28, LevelNumberInset = 5;
	internal const float LevelAmountTop = 38, LevelAmountRight = 35;
	internal const float LevelIconWidth = 35, LevelIconHeight = 20, LevelNumberFontSmall = 14;
	// CitadelHeroImage 46x46 in the level row's #HeroImage at ui-scale 50%, margin-left 8.
	internal const float LevelPortraitSize = 23, LevelPortraitGap = 8;
	internal static readonly Color LevelIconPlate = new( 1f, 1f, 1f, 48f / 255f ); // #ffffff30

	// hud_modifiers.vcss + hud_modifiers_icon.vcss: .hud_modifiers ui-scale 80%, .modifier_icons_only
	// .modifier 38x38 with 5px side margins and radius 3, the icon 32x32 inside a 3px white border,
	// #DebuffModifiers 7 above #BuffModifiers. #modifier_progress is the whole plate: buff #05A674ee,
	// debuff #FF410D80, MODIFIER_STATE_SILENCED #bc1dcaec, MODIFIER_STATE_STUNNED #ff0000ff.
	internal const float ModifierStripScale = .8f, ModifierPlate = 38, ModifierMargin = 5;
	internal const float ModifierIcon = 32, ModifierBorder = 3, ModifierRadius = 3, ModifierDebuffGap = 7;
	internal static readonly Color ModifierBuff = new( 5f / 255f, 166f / 255f, 116f / 255f, 238f / 255f ); // #05A674ee
	internal static readonly Color ModifierDebuff = new( 1f, 65f / 255f, 13f / 255f, 128f / 255f ); // #FF410D80
	internal static readonly Color ModifierSilenced = new( 188f / 255f, 29f / 255f, 202f / 255f, 236f / 255f ); // #bc1dcaec
	internal static readonly Color ModifierStunned = new( 1f, 0f, 0f ); // #ff0000ff
	internal static readonly Color ModifierBacker = new( 0, 0, 0, 170f / 255f ); // #000000aa

	// hud_objective_health.vcss: .objective 75 tall, .is_tier2 400 wide 40 down from the top and
	// centred, .is_titan 700x100 at margin-top 20; #top holds the 100x50 .entityImage and #name's 22px
	// oracle bold uppercase with a 10px black shadow; .HealthBars 98% wide 16 tall with
	// #healthbar_background black radius 3 and #bulletshield_background's 100px black bar 5 to its
	// right; #BackdoorProtection's 16x16 shield washed rgb(27,236,132) and 14px block uppercase label;
	// #roar_threshold_marker's 6x16 gold line scaled 1x1.75 over a 13px gold label 7 below;
	// #transformingLabel's 20px oracle uppercase white.
	internal const float ObjectiveHeight = 75, ObjectiveTier2Width = 400, ObjectiveTier2Top = 40;
	// hud_team_objective_health.vcss: #player_teams_container margin-top 100, .team_container 20.
	internal const float ObjectiveTeamsTop = 100, ObjectiveTeamGap = 20;
	internal const float ObjectiveTitanWidth = 700, ObjectiveTitanHeight = 100, ObjectiveTitanTop = 20;
	internal const float ObjectiveImageWidth = 100, ObjectiveImageHeight = 50;
	internal const float ObjectiveNameFont = 22, ObjectiveNameShadow = 10;
	internal const float ObjectiveBarsHeight = 16, ObjectiveBarsInset = 5, ObjectiveBarRadius = 3;
	internal const float ObjectiveShieldWidth = 100;
	internal const float BackdoorIcon = 16, BackdoorFont = 14, BackdoorLabelAlpha = .2f;
	internal const float RoarLineWidth = 6, RoarLineHeight = 16, RoarLineScale = 1.75f;
	internal const float RoarLabelFont = 13, RoarLabelGap = 7, RoarMarkerWidth = 80;
	internal const float TransformFont = 20;
	internal static readonly Color ObjectiveShieldFill = new( 1f, 165f / 255f, 0f ); // .ProgressBarLeft wash orange
	internal static readonly Color BackdoorShield = new( 27f / 255f, 236f / 255f, 132f / 255f ); // rgb(27, 236, 132)
	// #healthbar_progress .ProgressBarLeft's wash by the panel's relation to the viewer.
	internal static readonly Color ObjectiveFriend = OffWhite; // .friend
	internal static readonly Color ObjectiveNeutral = Shard; // .neutral, background-color shardColor

	// hud_castbars.vcss + hud.vcss' #hud_castbars: a 550-wide row centred on the HUD, its .castbar a
	// 60-tall plate on #000000aa at radius 4 with #cast_progress filling it in #B2A333FF and
	// .castbar_name's 30px white uppercase 20 in from its left; .hint's 14px white line sits at the
	// bottom-left, 40 in and 2 up, and only shows while the cast can be cancelled.
	internal const float CastBarWidth = 550, CastBarHeight = 60, CastBarRadius = 4;
	internal const float CastBarNameFont = 30, CastBarNameInset = 20;
	internal const float CastBarHintFont = 14, CastBarHintLeft = 40, CastBarHintBottom = 2;
	internal static readonly Color CastBarBacker = new( 0, 0, 0, 170f / 255f ); // #000000aa
	internal static readonly Color CastBarProgress = new( 178f / 255f, 163f / 255f, 51f / 255f, 1f ); // #B2A333FF

	// hud.vcss .death_button_hint: flow right, horizontal-align center, width 100%, background-color
	// offBlack, z-index 5, opacity and transform transition 0.3s; .death_button_hint Label padding-left
	// 20px and Label.emphasis 24px bold sansMono. The row authors no height, so its box is its label's line;
	// it authors no colour either, so its labels take the base style's offWhite. .replay_death starts at
	// translateY(-80px) and .deathReplayAvailable brings it to 0; a street-brawl match leaves it at -40.
	internal const float DeathHintFont = 24, DeathHintInset = 20;
	internal static readonly Color DeathHintPlate = OffBlack; // background-color offBlack

	// The interaction prompt the game floats over an interactable: panorama/layout/in_world_prompt_shop
	// .vxml over in_world_prompt_shop.vcss. .TriggerRoot's 32px caption (font-family exo) sits under
	// .inputTextContainer — an 80x80 rgb(255,168,38) plate at border-radius 8, margin-top 32 in from the
	// panel's edge and margin-bottom 16 down to the caption, holding .inputText's 64px bold black glyph
	// at padding-top -8 — and the pair rides .container's rgba(255,168,38,.15) bar. .basicText is the
	// caption. The spawn room's panel and the zipline's are the same parts at other sizes (a 128px cap
	// over a 48px caption), so the mount keeps the shop's and scales by these ratios.
	internal const float PromptCap = 80, PromptCapRadius = 8, PromptGlyph = 64;
	internal const float PromptCaption = 32, PromptCapGap = 16;
	internal static readonly Color PromptAccent = new( 1f, 168f / 255f, 38f / 255f ); // .inputTextContainer
	internal static readonly Color PromptBacker = new( 1f, 168f / 255f, 38f / 255f, .15f ); // .container
	internal static readonly Color PromptInk = new( 0, 0, 0 ); // .inputText's rgb(0,0,0)

	// hud_screen_effects_scope.vcss: #scope_left_bar / #scope_right_bar 35% of the screen each on
	// rgba(0,0,0,0.95), #scope_center's #scope_left and #scope_right filling the rest at the same wash,
	// and #scope_img a square of the screen's height carrying the scope art.
	internal const float ScopeSide = .35f, ScopeMaskAlpha = .95f;

	// hud.vcss .damage_offscreen (the off-screen enemy indicators) at 120x120, 140 for a player, with
	// its #unit_info 42x36 on a 3px rgba(139,0,0,.5) border (player 80x68 on colorEnemy over
	// rgba(255,194,194,.6)), a 30x36 #hero_icon and a 6px #health_container down the right.
	// hud_unit_indicators_v2.vcss @defines gate how far one reaches, and its distance classes carry the
	// alpha: distance_far 0.6 on 80%, distance_very_far 0.8 on 90%, distance_extremely_far 0.1 on 80%,
	// both of the last two compounding with the 0.6 their .Contents shares.
	internal const float OffscreenSize = 120, OffscreenPlayerSize = 140;
	internal const float OffscreenInfoWidth = 42, OffscreenInfoHeight = 36;
	internal const float OffscreenPlayerInfoWidth = 80, OffscreenPlayerInfoHeight = 68;
	internal const float OffscreenIconWidth = 30, OffscreenIconHeight = 36, OffscreenHealthWidth = 6;
	internal const float IndicatorAppear = 2000, IndicatorAppearLos = 10000;
	internal static readonly Color OffscreenBorder = new( 139f / 255f, 0f, 0f, .5f );
	internal static readonly Color OffscreenPlayerFill = new( 1f, 194f / 255f, 194f / 255f, .6f );

	// element_gun.vcss @defines and the client's citadel_crosshair_* convars at their registered defaults:
	// the reticle draws at the HUD root's 100% scale, so these are CSS pixels.
	internal static readonly Color CrosshairArcColor = Color.White; // @define crosshairColor1..4: white
	internal const float CrosshairArcLength = 15, CrosshairArcThickness = 4; // .crosshair__arc arcSize 15px, 4px tall
	internal const float CrosshairArcBorder = 1; // .crosshair__arc border: 1px solid black
	internal const float CrosshairArcGap = 4; // @define cppArcDefaultOffset: 4.0
	// .crosshair__pip: a white square at .crosshair__pip--green's 0.75, its .crosshair__pipborder the same
	// square plus a 1px black edge — 8x8 around the pip's 6x6 — at 0.85. The pip's inner edge sits
	// cppPipDefaultOffset 7 from the middle and spreads with the cone; cppBlackPipDefaultOffset 2 puts the
	// --black pair closer in, and that pair is opacity 0 until a client shows it, so it is not drawn.
	internal const float CrosshairPip = 6, CrosshairPipGap = 7, CrosshairPipBorder = 1;
	internal const float CrosshairPipOpacity = .75f, CrosshairPipBorderOpacity = .85f;
	internal const float CrosshairSpreadScale = 3.6f; // crosshair_spread_scale: cone degrees to gap pixels
	internal const float CrosshairDotSize = 4, CrosshairDotOpacity = .7f; // citadel_crosshair_dot_size/_opacity
	internal const float CrosshairDotOutline = 8; // .crosshair__dotborder 8x8, 2px black
	internal const float CrosshairDotOutlineOpacity = .7f; // citadel_crosshair_dot_outline_opacity
	internal const float CrosshairBlackCircle = 7; // .crosshair__blackcircle 7x7
	internal static readonly Color CrosshairBlackCircleColor = new( 0, 0, 0, 136f / 255f ); // wash #00000088
	// #hit_markers: hit_marker 20x2 at rotateZ(±45deg) translate(±40px, ±40px), which puts each bar
	// 56.57px out on the diagonals; hitMarkerColor white, hitMarkerCritColor yellow over a 10px red shadow.
	internal const float HitMarkerLength = 20, HitMarkerThickness = 2, HitMarkerReach = 56.57f;
	internal const float HitMarkerTime = .1f; // citadel_crosshair_hit_marker_duration: 0.1
	internal static readonly Color HitMarker = Color.White;
	internal static readonly Color HitMarkerCrit = Color.Yellow;
	internal static readonly Color HitMarkerCritGlow = Color.Red;
	internal const float HitMarkerGlow = 10;
	// element_charges.vcss: one .charge per stamina point, .charge_fg a 125x125 circle drawn as an 8px
	// border of elementBGColor (element_common.vcss: white) over .charge_bg's 123x123 at 4px black. .charge
	// sits at opacity .5 inside #charges_container at .8, so the ring shows at .4. .charging recolours a
	// point's border rgb(255,238,0), .draining rgb(235,89,44); .charge_drained is 8px red growing to 1.25
	// over the 1s 'stam_drained' keyframes.
	internal const float StaminaArcDiameter = 125, StaminaArcThickness = 8;
	internal const float StaminaBackerDiameter = 123, StaminaBackerThickness = 4;
	internal const float StaminaArcOpacity = .4f;
	internal static readonly Color StaminaArc = Color.White;
	internal static readonly Color StaminaDraining = new( 235f / 255f, 89f / 255f, 44f / 255f );
	internal static readonly Color StaminaCharging = new( 1f, 238f / 255f, 0f ); // rgb(255, 238, 0)
	internal static readonly Color StaminaDrained = Color.Red;
	// hud.vcss #damage_indicator_radar: 800px at ui-scale 50%, so a 400px ring on screen; .damage_arrow_icon
	// washes colorEnemy and pulses over 0.6s. The stylesheet draws the on-screen indicators on its canvas,
	// so the wedge's width and span are the mount's read of that ring rather than a stylesheet number.
	internal const float DamageRadarDiameter = 400, DamageIndicatorWidth = 8;
	internal const float DamageIndicatorTime = 1, DamageIndicatorPulse = .6f;
	internal const float DamageIndicatorArc = .12f; // a 43-degree wedge of the ring

	// hud_weapon_clip.vcss: .clip background-color #00000027 margin-right 5, opacity 0.8;
	// #progress_bar 8x10 white — one cell per round in the clip. hud.vcss #out_of_ammo_label:
	// 30px colorEnemy with a 10px colorEnemy glow, margin-top 200 from the reticle, pulsing
	// #DB0000 to #FF9696 every second.
	internal const float ClipCellWidth = 8, ClipCellHeight = 10, ClipGap = 5, ClipOpacity = .8f;
	internal static readonly Color ClipBacker = new( 0, 0, 0, 39f / 255f ); // #00000027
	internal const float AmmoLabelFont = 30, AmmoLabelOffset = 200, AmmoLabelGlow = 10;
	internal static readonly Color AmmoPulseDark = new( 219f / 255f, 0, 0 ); // rgba(219, 0, 0, 1)
	internal static readonly Color AmmoPulseLight = new( 1f, 150f / 255f, 150f / 255f ); // rgba(255, 150, 150, 1)
	internal static readonly Color AmmoLabelLow = new( 1f, 65f / 255f, 13f / 255f ); // #low_ammo_label's #FF410D

	/// <summary>
	/// The one scale the fixed chrome shares: the container's 120% ui-scale over the HUD root's resolution
	/// factor. Panorama lays the HUD out in CSS pixels, so the chrome is the same size at every resolution;
	/// the root factor only shrinks it below the 1920 the stylesheet's margins are authored for, which keeps
	/// the cluster and its row on screen on a smaller viewport. Scaling with the viewport instead (1.6 at
	/// 1440p, 2.4 at 4K) pushed the chrome past the screen edges.
	/// </summary>
	internal static float ChromeScale( Vector2 viewport ) => ContainerScale * RootScale( viewport );

	/// <summary>The HUD root's share of the 1920 the stylesheet's margins are authored for.</summary>
	internal static float RootScale( Vector2 viewport ) => MathF.Min( 1f, viewport.x / HudClampWidth );

	/// <summary>#cooldown_mask's height: the remaining share of the cooldown, wiped from the top.</summary>
	internal static float CooldownMask( float remaining, float total ) =>
		total > 0 && float.IsFinite( remaining ) ? Math.Clamp( remaining / total, 0, 1 ) : 0;

	/// <summary>The clip's lit share: whole rounds, or the rounds a running reload has put back.</summary>
	internal static float ClipFill( int remaining, int capacity, float reloadLeft, float reloadTotal )
	{
		if ( capacity <= 0 ) return 0;
		float shown = reloadTotal > 0 && reloadLeft > 0 ? capacity * (1 - Math.Clamp( reloadLeft / reloadTotal, 0, 1 ) ) : remaining;
		return Math.Clamp( shown / capacity, 0, 1 );
	}

	/// <summary>One stamina bar's fill: the whole points above it, the fraction of the point on it.</summary>
	internal static float StaminaFill( float stamina, int index ) => Math.Clamp( stamina - index, 0, 1 );

	/// <summary>
	/// The half ring under the reticle split into one slice per stamina point, the way element_charges
	/// gives each point its own .charge. A slice loses the ring's own thickness at both ends, which is the
	/// gap that keeps two charges reading as two.
	/// </summary>
	internal static float StaminaSliceStart( float points, int index ) =>
		MathF.PI * index / points + StaminaSliceGap( points ) * .5f;

	internal static float StaminaSliceSweep( float points ) => MathF.PI / points - StaminaSliceGap( points );

	static float StaminaSliceGap( float points ) =>
		MathF.Min( StaminaArcThickness / (StaminaArcDiameter * .5f), MathF.PI / points * .5f );

	// #health_bar and #healthLines share hud_health.vcss' opacity-mask,
	// panorama/images/hud/healthbar/healthbar_backer_mask.vsvg: a wedge whose left edge drops straight
	// down at 1.01% of the bar's width to 97.6% of its height and then cuts in to the tip at the bottom,
	// and whose right edge runs from 99% at the top to 24.1% at the bottom tip.
	internal const float HealthMaskLeft = .0101f, HealthMaskRightTop = .99f, HealthMaskRightBottom = .241f;
	internal const float HealthMaskShoulder = .976f;

	internal static float HealthMaskLeftAt( float down ) =>
		down <= HealthMaskShoulder ? HealthMaskLeft
			: HealthMaskLeft + (HealthMaskRightBottom - HealthMaskLeft) * (down - HealthMaskShoulder) / (1 - HealthMaskShoulder);

	internal static float HealthMaskRightAt( float down ) =>
		HealthMaskRightTop + (HealthMaskRightBottom - HealthMaskRightTop) * down;

	// The distance bands the off-screen indicators report at (hud_unit_indicators_v2.vcss @defines), and
	// the scale and alpha their distance classes leave on the entry: distance_far's .Contents 80% at
	// 0.6, distance_very_far's own 90% at 0.8 over it, distance_extremely_far's 80% at 0.1.
	internal const float IndicatorNormal = 2000, IndicatorFar = 3000, IndicatorVeryFar = 5000, IndicatorExtremelyFar = 10000;

	internal static void IndicatorFade( float distance, out float scale, out float alpha )
	{
		if ( distance <= IndicatorNormal ) (scale, alpha) = (1f, 1f);
		else if ( distance <= IndicatorFar ) (scale, alpha) = (.8f, .6f);
		else if ( distance <= IndicatorVeryFar ) (scale, alpha) = (.72f, .48f);
		else if ( distance <= IndicatorExtremelyFar ) (scale, alpha) = (.64f, .06f);
		else (scale, alpha) = (.64f, 0f);
	}

	/// <summary>
	/// The spirit jar's fill: how far the level's own souls have climbed toward the next one, by the
	/// thresholds m_mapLevelInfo gives the two levels. A hero at the curve's last level is full.
	/// </summary>
	internal static float LevelFill( int level, int souls, IReadOnlyList<DeadlockHeroData.LevelStep> steps )
	{
		if ( steps is null || steps.Count < 2 ) return 0f;
		var index = Math.Clamp( level, 1, steps.Count ) - 1;
		int from = steps[index].Souls;
		if ( index + 1 >= steps.Count ) return 1f;
		int to = steps[index + 1].Souls;
		return to > from ? Math.Clamp( (souls - from) / (float)(to - from), 0f, 1f ) : 1f;
	}

	/// <summary>
	/// The ability row's cooldown-end flare: 0 before the blip, 1 at its 0.5s peak, back to 0 — the
	/// AbilityCooldownEndChanged keyframes the plate washes violet through.
	/// </summary>
	internal static float ReadyFlash( float elapsed )
	{
		if ( elapsed < 0 || elapsed >= AbilityFlashTime ) return 0;
		float t = elapsed / AbilityFlashTime;
		return t <= .5f ? t * 2 : 2 - t * 2;
	}

	/// <summary>
	/// .ability_upgrade_available .ability_bg's IconClickable pulse: 0 at the start of its second, 1 at the
	/// halfway point, 0 again as it repeats.
	/// </summary>
	internal static float TrainablePulse( float now )
	{
		if ( !float.IsFinite( now ) ) return 0;
		float t = now % AbilityTrainableTime;
		if ( t < 0 ) t += AbilityTrainableTime;
		return t <= AbilityTrainableTime * .5f ? t * 2 / AbilityTrainableTime : 2 - t * 2 / AbilityTrainableTime;
	}

	// The soul glyph is the game's own icon_soul.vsvg — the vector #hudCurGoldIcon names — drawn as a
	// `contain` fit about the point it is given and washed the colour the caller paints. The mount loads its
	// own raster of that vector once; an install that ships no such icon says so once and the callers draw
	// nothing.
	static Texture soulIcon;
	static bool soulTried;

	internal static Texture SoulIcon()
	{
		if ( soulTried ) return soulIcon;
		soulTried = true;
		if ( Texture.Load( DeadlockMounts.Path( "panorama/images/hud/icons/icon_soul.vsvg" ), false ) is { IsValid: true, IsError: false } icon )
			soulIcon = icon;
		else
			Log.Warning( "Soul glyph: the install has no panorama/images/hud/icons/icon_soul.vsvg, so the soul counters draw no icon." );
		return soulIcon;
	}

	internal static void SoulGlyph( Painter painter, Vector2 center, float width, float height, Color tint )
	{
		if ( SoulIcon() is not { } icon ) return;
		float fit = MathF.Min( width / icon.Width, height / icon.Height );
		var size = new Vector2( icon.Width, icon.Height ) * fit;
		painter.Texture( icon, new Rect( center - size * .5f, size ), tint, FilterMode.Bilinear );
	}
}
