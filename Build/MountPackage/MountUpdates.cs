using Sandbox.Internal;

namespace Deadlock;

// The s&box project compiler inserts this marker for OnUpdate overrides. The standalone
// MSBuild package needs it explicitly or Scene never adds the components to its update set.
public sealed partial class DeadlockAnimator : IUpdateSubscriber { }
public sealed partial class DeadlockBreakableRespawn : IUpdateSubscriber { }
public sealed partial class DeadlockEncounters : IUpdateSubscriber { }
public sealed partial class DeadlockCritter : IUpdateSubscriber { }
public sealed partial class DeadlockCapturePoint : IUpdateSubscriber { }
public sealed partial class DeadlockFlexes : IUpdateSubscriber { }
public sealed partial class DeadlockFloatingHealth : IUpdateSubscriber { }
public sealed partial class DeadlockRegenerationZone : IUpdateSubscriber { }
public sealed partial class DeadlockOrbStation : IUpdateSubscriber { }
public sealed partial class DeadlockHolidayTree : IUpdateSubscriber { }
public sealed partial class DeadlockFireworks : IUpdateSubscriber { }
public sealed partial class DeadlockHideoutClock : IUpdateSubscriber { }
public sealed partial class DeadlockVents : IUpdateSubscriber { }
public sealed partial class DeadlockSnowSurface : IUpdateSubscriber { }
public sealed partial class DeadlockBridge : IUpdateSubscriber { }
public sealed partial class DeadlockBridgeBonus : IUpdateSubscriber { }
public sealed partial class DeadlockTeamStation : IUpdateSubscriber { }
public sealed partial class DeadlockLaneShop : IUpdateSubscriber { }
public sealed partial class DeadlockHideoutCat : IUpdateSubscriber { }
public sealed partial class DeadlockTeamPickup : IUpdateSubscriber { }
public sealed partial class DeadlockBonk : IUpdateSubscriber { }
public sealed partial class DeadlockHideoutButton : IUpdateSubscriber { }
public sealed partial class DeadlockHotelDoor : IUpdateSubscriber { }
public sealed partial class DeadlockSouls : IUpdateSubscriber { }
public sealed partial class DeadlockTunnel : IUpdateSubscriber { }
public sealed partial class DeadlockZiplines : IUpdateSubscriber, IFixedUpdateSubscriber { }
public sealed partial class DeadlockClimbRopes : IFixedUpdateSubscriber { }
public sealed partial class DeadlockLaneRoutes : IUpdateSubscriber { }
public sealed partial class DeadlockProjectorShaft : IPreRenderSubscriber { }
public sealed partial class DeadlockSmokeCard : IPreRenderSubscriber { }
public sealed partial class DeadlockVeil : IPreRenderSubscriber { }
public sealed partial class DeadlockWindowFrost : IPreRenderSubscriber { }
public sealed partial class DeadlockHero : IUpdateSubscriber { }
public partial class DeadlockMap : IUpdateSubscriber { }
public sealed partial class DeadlockTrainingPortal : IUpdateSubscriber { }
public sealed partial class DeadlockMapAudio : IUpdateSubscriber { }
public sealed partial class DeadlockMapLighting : IUpdateSubscriber { }
public sealed partial class DeadlockMapTrigger : IUpdateSubscriber { }
public sealed partial class DeadlockMapAttachment : IPreRenderSubscriber, IUpdateSubscriber { }
public abstract partial class DeadlockModelPass : IUpdateSubscriber { }
public sealed partial class DeadlockParticleEffect : IUpdateSubscriber { }
public sealed partial class DeadlockPracticeTarget : IUpdateSubscriber { }
public sealed partial class DeadlockPracticeBall : IUpdateSubscriber { }
public sealed partial class DeadlockRotor : IUpdateSubscriber { }
public sealed partial class DeadlockShopAudio : IUpdateSubscriber { }
public sealed partial class DeadlockStore : IUpdateSubscriber { }
public sealed partial class DeadlockMidboss : IUpdateSubscriber { }
public sealed partial class DeadlockMidbossDrop : IUpdateSubscriber { }
public sealed partial class DeadlockRift : IUpdateSubscriber { }
public sealed partial class DeadlockSmallRoute : IUpdateSubscriber { }
public sealed partial class DeadlockCourtBall : IUpdateSubscriber { }
public sealed partial class DeadlockStorm : IUpdateSubscriber { }
public sealed partial class DeadlockTowerBell : IUpdateSubscriber { }
public sealed partial class MountedTrooperAnimator : IUpdateSubscriber { }
public sealed partial class DeadlockTrain : IUpdateSubscriber { }
public sealed partial class DeadlockTrainAudio : IUpdateSubscriber { }
public sealed partial class PracticeChampion : IUpdateSubscriber { }
public sealed partial class MountedLaneTrooper : IUpdateSubscriber { }
public sealed partial class MountedTrooperMedic : IUpdateSubscriber { }
public sealed partial class MountedPlantNpc : IUpdateSubscriber { }
