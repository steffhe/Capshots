using System;

// Shared, tested geometry for a small squad stage and bounded result actions.
public static class LobbyPresentationRules
{
    public static int VisiblePads(int capacity, int occupied)
    {
        if (capacity <= 0) return 0;
        // Keep one invitation bay where possible; no need to reserve four empty platforms.
        return Math.Min(capacity, Math.Max(1, Math.Min(capacity, Math.Max(0, occupied) + 1)));
    }

    // Adapt logical panel dimensions before scaling; preserve at least a usable scroll area.
    public static float CosmeticPanelWidth(float available) => Math.Max(480f, Math.Min(680f, available));
    public static float CosmeticPanelHeight(float available) => Math.Max(550f, Math.Min(860f, available));
    public static float CosmeticActionHeight(float displayScale, float fit) =>
        Math.Max(46f, Math.Min(88f, 44f/Math.Max(.01f,displayScale*fit)));

    public const float CosmeticInventoryTop = 190f, CosmeticMinimumInventory = 196f;
    public static float CosmeticFooterHeight(float actionHeight, bool compact)
    {
        float doneHeight = Math.Max(52f, actionHeight);
        return compact ? 76f + doneHeight : 94f + doneHeight + actionHeight;
    }

    public static bool CompactCosmeticFooter(float panelHeight, float actionHeight) =>
        panelHeight - CosmeticInventoryTop - CosmeticFooterHeight(actionHeight, false) < CosmeticMinimumInventory;

    // On narrow displays use tabs instead of compressing the two-column hangar.
    public static bool UseLobbyTabs(float width, float height) => width < Math.Max(1f, height) * 1.18f;
    public static bool UseCompactHangar(bool tabs, bool phone, int pixelHeight) => !tabs && (phone || pixelHeight < 700);

    // Physical/CSS display units per layout unit, including CanvasScaler and panel fit.
    public static float TouchHeight(float displayScale, float fit) =>
        Math.Max(48f, Math.Min(60f, 44f / Math.Max(.01f, displayScale * fit)));
    public static float CompactMatchHeight(float designHeight) => Math.Min(262f, Math.Max(230f, designHeight - 418f));

    // Immersive shots frame occupied bays only; compact previews can still show an invitation bay.
    public static int HangarPads(int capacity, int occupied, bool immersive) =>
        immersive ? Math.Min(Math.Max(0,capacity),Math.Max(1,occupied)) : VisiblePads(capacity, occupied);

    public static float StageSize(int count, float aspect, float spacing) =>
        Math.Max(1.58f, (Math.Max(0, count - 1) * spacing + 2.65f) / (2f * Math.Max(1f, aspect)));

    public static float FitSize(float width, float height, float aspect, float regionWidth, float regionHeight) =>
        Math.Max(1.15f, Math.Max(width / (2f * Math.Max(.1f,aspect) * Math.Max(.1f,regionWidth)), height / (2f * Math.Max(.1f,regionHeight))));

    // Swept radius of an off-centre rectangular silhouette around the avatar's yaw axis.
    public static float SweptRadius(float centerX,float centerZ,float extentX,float extentZ)
    {
        float x=Math.Abs(centerX)+Math.Max(0f,extentX), z=Math.Abs(centerZ)+Math.Max(0f,extentZ);
        return (float)Math.Sqrt(x*x+z*z);
    }

    // One exact frustum-axis constraint. At distance d, a point (p,z) is inside
    // the viewport iff p-upper*(d+z) <= camera <= p-lower*(d+z).
    // Intersect those intervals for every corner instead of adding worst-case
    // depth padding to the entire squad.
    public struct PerspectiveAxis
    {
        private float lower, upper, lowerConstant, upperConstant;
        private bool hasPoints;
        public PerspectiveAxis(float regionMin,float regionMax,float tangent)
        {
            lower=(2f*regionMin-1f)*tangent;
            upper=(2f*regionMax-1f)*tangent;
            lowerConstant=float.NegativeInfinity;
            upperConstant=float.PositiveInfinity;
            hasPoints=false;
        }
        public void Add(float position,float depth)
        {
            lowerConstant=Math.Max(lowerConstant,position-upper*depth);
            upperConstant=Math.Min(upperConstant,position-lower*depth);
            hasPoints=true;
        }
        public void AddSphere(float position,float depth,float radius)
        {
            // Support of a sphere against each frustum plane; unlike a cube
            // this does not pay for nonexistent diagonal weapon corners.
            float r=Math.Max(0f,radius);
            lowerConstant=Math.Max(lowerConstant,position-upper*depth+r*(float)Math.Sqrt(1f+upper*upper));
            upperConstant=Math.Min(upperConstant,position-lower*depth-r*(float)Math.Sqrt(1f+lower*lower));
            hasPoints=true;
        }
        public float MinimumDistance => hasPoints ? Math.Max(0f,(lowerConstant-upperConstant)/Math.Max(.00001f,upper-lower)) : 0f;
        public float Center(float distance)
        {
            if(!hasPoints) return 0f;
            return ((lowerConstant-upper*distance)+(upperConstant-lower*distance))*.5f;
        }
        public float ClampCenter(float desired,float distance)
        {
            if(!hasPoints) return desired;
            float min=lowerConstant-upper*distance,max=upperConstant-lower*distance;
            return min>max ? (min+max)*.5f : Math.Max(min,Math.Min(max,desired));
        }
    }

    // Horizontal silhouette of a sphere in a perspective image. Tangent rays
    // give exact projected endpoints without treating the sphere as a cube.
    public static void ProjectSphere(float x,float depth,float radius,float tangent,out float left,out float right)
    {
        float z=Math.Max(depth,radius+.0001f);
        double den=(double)z*z-radius*radius;
        double center=(double)x*z;
        double spread=radius*Math.Sqrt(Math.Max(0d,(double)x*x+den));
        left=.5f+(float)((center-spread)/den)/(2f*tangent);
        right=.5f+(float)((center+spread)/den)/(2f*tangent);
    }

    public const float ArrivalCameraLeadSeconds=.42f, ArrivalCameraTolerance=.04f;
    public const float SquadTransitionSeconds=.60f;
    public static float SquadTransitionProgress(float elapsed)
    {
        float t=Math.Max(0f,Math.Min(1f,elapsed/SquadTransitionSeconds));
        return t*t*(3f-2f*t);
    }
    // A preferred vertical occupancy is subordinate to the hard silhouette fit. The stage fits
    // bodies, not gun envelopes, so this is what stops a solo drone from filling the screen.
    public static float HeroOccupancy(int count)=>count<=1?.80f:count==2?.76f:count==3?.72f:.68f;
    public static float PreferredHeroDistance(float projectedHeight,float centerDepth,float tangent,float regionHeight,int count)
        => Math.Max(0f,projectedHeight/(2f*Math.Max(.01f,tangent)*Math.Max(.01f,regionHeight)*HeroOccupancy(count))-centerDepth);
    public static bool ArrivalCameraReady(float currentSize,float targetSize,float elapsed,bool immediate)
        => immediate || elapsed>=ArrivalCameraLeadSeconds || currentSize>=targetSize-ArrivalCameraTolerance;

    public const float DepartureHeight=1.55f, DepartureDepth=.55f, DepartureFinalScale=.28f;
    public static float DepartureLift(float progress)
    {
        float t=Math.Max(0f,Math.Min(1f,progress));
        return t*t;
    }

    // A bounded correction in world units; reproject after widening the gap,
    // because a nearer hero can overlap a farther teammate even in separate bays.
    public static float ProjectedGapAdjustment(float leftRight,float rightLeft,float gap,float depth,float tangent)
        => Math.Max(0f,Math.Min(.65f,(leftRight+gap-rightLeft)*2f*Math.Max(.1f,depth)*Math.Max(.1f,tangent)));

    // Tightly enclose one coordinate of a corner rotated over a limited yaw
    // interval. Endpoints plus derivative-zero extrema give the exact range.
    public static void YawRange(float x,float z,float minDegrees,float maxDegrees,out float min,out float max)
    {
        double a=minDegrees*Math.PI/180,b=maxDegrees*Math.PI/180;
        double lo=x*Math.Cos(a)+z*Math.Sin(a), hi=x*Math.Cos(b)+z*Math.Sin(b);
        double low=Math.Min(lo,hi),high=Math.Max(lo,hi);
        double peak=Math.Atan2(z,x),radius=Math.Sqrt(x*x+z*z);
        for(int k=-2;k<=2;k++)
        {
            double p=peak+k*Math.PI;
            if(p>=a && p<=b) { double v=(k%2==0?1:-1)*radius;low=Math.Min(low,v);high=Math.Max(high,v); }
        }
        min=(float)low;max=(float)high;
    }

    // A perspective lineup has depth: allow for the nearest geometry and the
    // off-centre viewport's parallax instead of assuming an orthographic plane.
    public static float PerspectiveDepthAllowance(float nearDepth, float farDepth, float centerX, float centerY, float width, float height)
    {
        float span = Math.Max(0f, farDepth-nearDepth);
        float parallax = Math.Max(0f, Math.Max((Math.Abs(centerX-.5f)-width*.5f)/Math.Max(.1f,width), (Math.Abs(centerY-.5f)-height*.5f)/Math.Max(.1f,height)));
        return Math.Max(.15f, -nearDepth + span*parallax + .20f);
    }

    // Center the camera within the intersection of the projected constraints
    // at the near/far planes, including viewports entirely to one side.
    public static float PerspectiveCenterOffset(float distance, float nearDepth, float farDepth, float center, float size, float tangent)
    {
        float lower = (center-size*.5f-.5f)*2f*tangent;
        float upper = (center+size*.5f-.5f)*2f*tangent;
        return ((lower+upper)*distance + Math.Min(upper*nearDepth,upper*farDepth) +
            Math.Max(lower*nearDepth,lower*farDepth))*.5f;
    }

    // Each label owns one disjoint lane in the usable stage region. Values are normalized.
    public static float NameplateWidth(float regionWidth,int count,float preferredWidth,float gap) =>
        Math.Max(0f,Math.Min(preferredWidth,regionWidth/Math.Max(1,count)-gap));

    public static float NameplateCenter(float regionStart,float regionWidth,int count,int rank,float width,float desired)
    {
        float lane=regionWidth/Math.Max(1,count);
        float low=regionStart+rank*lane+width*.5f, high=regionStart+(rank+1)*lane-width*.5f;
        return Math.Max(low,Math.Min(high,desired));
    }

    public static float LaunchProgress(float elapsed) => Math.Max(0f,Math.Min(1f,(elapsed-.7f)/2.3f));

    public static float CountdownElapsed(int countdown,int remainingMs)
    {
        if(countdown<0)return 0f;
        // Older/local test snapshots may omit the remaining time; retain the integer fallback.
        if(remainingMs<=0)return 3f-Math.Max(0,Math.Min(3,countdown));
        return 3f-Math.Max(0,Math.Min(3000,remainingMs))/1000f;
    }

    // Actor-based order is identical on each client, independent of local slot ordering.
    public static float LaunchStagger(int actor) => (Math.Max(0,actor)%4)*.06f;

    // The launch follows the three second countdown: ignition (0-0.5 s, the platforms light), a slow
    // hover rise on building thrust, then the boost during LIFT-OFF: the drones climb out of the hangar
    // into the sky, shrinking with distance (LaunchShrink) while the camera pans up after them
    // (LaunchPan), and each vanishes in a star blink at the top (LaunchBlink). Every machine covers
    // the sky they left with the loading screen at LaunchCoverAt, before the host's deployment and the
    // scene load, so the empty hangar is never shown.
    public const float LaunchBoostAt = 1.6f, LaunchBoostTime = .75f, LaunchCoverAt = 2.70f;
    // Metres the boost climbs before the drone vanishes, and the blink's length and lead on the apex
    public const float LaunchApex = 24f, LaunchBlinkTime = .3f;
    private const float LaunchMaxStagger = .18f, LaunchBlinkLead = LaunchBlinkTime * DeploymentRules.BlinkPeak;

    private static float LaunchClock(float elapsed, float stagger)
        => elapsed - Math.Max(0f, Math.Min(LaunchMaxStagger, stagger));

    // Slow hover rise, then strong acceleration to the apex, reached before the cover even by the
    // last of the stagger.
    public static float LaunchHeight(float elapsed, float stagger = 0f)
    {
        float t = LaunchClock(elapsed, stagger);
        if (t <= .5f) return 0f;
        if (t <= LaunchBoostAt)
        {
            float lift = (t-.5f)/(LaunchBoostAt-.5f);
            return .55f*lift*lift;
        }
        float boost = Math.Max(0f, Math.Min(1f,(t-LaunchBoostAt)/LaunchBoostTime));
        return .55f + LaunchApex*boost*boost*boost;
    }

    // A boosting drone's size: smaller the farther it has climbed, gone at the apex (behind its blink)
    public static float LaunchShrink(float elapsed, float stagger = 0f)
    {
        float boost = (LaunchClock(elapsed, stagger)-LaunchBoostAt)/LaunchBoostTime;
        if (boost <= 0f) return 1f;
        return boost >= 1f ? 0f : 1f - .8f*boost*boost;
    }

    // The star blink a launched drone vanishes in, 0 to 1 (DeploymentRules.BlinkFlare gives its size):
    // at its brightest as the drone reaches the apex.
    public static float LaunchBlink(float elapsed, float stagger = 0f)
        => Math.Max(0f, Math.Min(1f,
            (LaunchClock(elapsed, stagger)-(LaunchBoostAt+LaunchBoostTime-LaunchBlinkLead))/LaunchBlinkTime));

    // How far the hangar camera turns from its framing towards the climbing squad (0 to 1), from the
    // squad's average height: it pans up after them and keeps them just above the middle.
    public static float LaunchPan(float rise) => .92f * Smooth(Math.Max(0f, Math.Min(1f, (rise-.3f)/3f)));

    // The hangar camera during a launch, as a share of its framed distance: easing in a little while the
    // engines light, then pulling back as the drones boost away. 1 outside a launch.
    public static float LaunchDolly(float elapsed)
    {
        if (elapsed < 0f) return 1f;
        float push = Smooth(Math.Min(1f, elapsed / 1.2f));
        float pull = Smooth(Math.Max(0f, Math.Min(1f, (elapsed - (LaunchBoostAt - .5f)) / .9f)));
        return 1f - .05f * push + .1f * pull;
    }

    private static float Smooth(float t) => t * t * (3f - 2f * t);

    // Building through the hover, full for the boost, cut as the drone vanishes
    public static float LaunchThrust(float elapsed, float stagger = 0f)
    {
        float t = LaunchClock(elapsed, stagger);
        if (t < 0f) return 0f;
        if (t < LaunchBoostAt) return .15f + .5f*Math.Min(1f,t/LaunchBoostAt);
        return Math.Max(0f, Math.Min(1f, (LaunchBoostAt+LaunchBoostTime-t)/.1f));
    }

    public static float FooterActionWidth(float width, int actions, bool compact) =>
        Math.Min(compact ? 216f : 238f, Math.Max(1f, (width * .66f - 24f - (actions - 1) * 8f) / Math.Max(1, actions)));

    public static float FooterActionLeft(float width, int actions, float buttonWidth, int index) =>
        width - 18f - actions * buttonWidth - (actions - 1) * 8f + index * (buttonWidth + 8f);
}
