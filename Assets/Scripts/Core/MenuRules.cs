// Pure rules behind the menus' layout and cosmetic cards, kept out of the uGUI code so they can be
// tested: the safe area as canvas anchors, how many cards fit across a grid, when a screen counts
// as compact (small browser windows, 4:3, phones in landscape), XP progress, the next cosmetic
// unlock, a cosmetic card's state, and a new player's first-session stage (which card leads the home
// page). Used by UITheme.Components, the Launcher and CustomizeMenu.
public static class MenuRules
{
    // Where a new player is on their way into online play: the range tutorial first, then easy
    // offline matches vs bots until they've won one, finished three or played ten minutes, then
    // Quick Play. newPlayer: the profile started this flow with no matches played; an older profile
    // that already has matches is never sent back to it.
    public enum FirstSession { Tutorial = 0, Bots = 1, Ready = 2 }
    public const int FirstSessionMatches = 3, FirstSessionSeconds = 600;

    public static FirstSession FirstSessionStage(bool newPlayer, bool completedTutorial, int matches, int wins, int secondsPlayed)
    {
        if (!newPlayer && matches > 0) return FirstSession.Ready;
        if (wins > 0 || matches >= FirstSessionMatches || secondsPlayed >= FirstSessionSeconds) return FirstSession.Ready;
        return completedTutorial || matches > 0 ? FirstSession.Bots : FirstSession.Tutorial;
    }

    // The design is laid out for 1920x1080; narrower or shorter screens get the compact layout
    public const float ReferenceWidth = 1920f, ReferenceHeight = 1080f;
    public const float CompactAspect = 1.5f;
    public const float CompactHeight = 640f;

    // Main-menu content reserves the navigation (including the co-op tag) and footer.
    public const float MobileTopClearance = 110f, MobileBottomClearance = 56f, MobileSideMargin = 24f;

    // Both home columns together use at most 64% of the space between their outer edges,
    // leaving a centre lane even on a narrow tablet or resized browser.
    public static float HomeSideWidth(float safeWidth, float leftInset, float rightInset)
    {
        return System.Math.Max(0f, (safeWidth - leftInset - rightInset) * 0.32f);
    }

    // Both menu previews use a camera-facing drone: screen-right input turns its front
    // to screen-right, which is negative rotation about the scene's up axis.
    public static float PreviewTurnDegrees(float horizontalInput, float sensitivity) => -horizontalInput * sensitivity;
    public static float PreviewSpinSpeed(float previous,float step,float dt,bool dragging,float stick)
    {
        if(dt<=0f) return previous;
        if(dragging) return previous+(step/dt-previous)*(1f-(float)System.Math.Exp(-dt*20f));
        if(System.Math.Abs(stick)>.15f) return PreviewTurnDegrees(stick,200f);
        return previous*(float)System.Math.Exp(-dt*3f);
    }

    // Shared ray-plane aiming for the lobby and award-stage display gun. The
    // plane must stay ahead of the near camera even in a tight hero close-up.
    public static UnityEngine.Vector2 PreviewAim(UnityEngine.Ray ray,UnityEngine.Vector3 cameraPosition,
        UnityEngine.Vector3 cameraForward,UnityEngine.Vector3 mountPosition,UnityEngine.Quaternion rest)
    {
        float depth=UnityEngine.Vector3.Dot(mountPosition-cameraPosition,cameraForward);
        if(depth<=.08f) return UnityEngine.Vector2.zero;
        float offset=UnityEngine.Mathf.Min(3f,depth*.65f);
        var plane=new UnityEngine.Plane(-cameraForward,mountPosition-cameraForward*offset);
        if(!plane.Raycast(ray,out float distance)) return UnityEngine.Vector2.zero;
        var look=ray.GetPoint(distance)-mountPosition;
        if(look.sqrMagnitude<.0001f) return UnityEngine.Vector2.zero;
        var local=UnityEngine.Quaternion.Inverse(rest)*look.normalized;
        float yaw=UnityEngine.Mathf.Atan2(local.x,local.z)*UnityEngine.Mathf.Rad2Deg;
        float pitch=-UnityEngine.Mathf.Asin(UnityEngine.Mathf.Clamp(local.y,-1f,1f))*UnityEngine.Mathf.Rad2Deg;
        return new UnityEngine.Vector2(UnityEngine.Mathf.Clamp(yaw/55f,-1f,1f),UnityEngine.Mathf.Clamp(-pitch/35f,-1f,1f));
    }

    public static UnityEngine.Quaternion PreviewAimRotation(UnityEngine.Vector2 normalized)
        => UnityEngine.Quaternion.Euler(-normalized.y*35f,normalized.x*55f,0f);

    // Uniformly fit content into a bounded area without enlarging it.
    public static float FitScale(float width, float height, float availableWidth, float availableHeight)
    {
        if (width <= 0f || height <= 0f) return 1f;
        return Clamp01(System.Math.Min(availableWidth / width, availableHeight / height));
    }

    // A phone panel's height: the shape of the room it has, between these limits. In landscape the
    // panel is shorter and its list scrolls, so FitScale doesn't shrink its text and buttons as much.
    public static float PhonePanelHeight(float width, float availableWidth, float availableHeight, float min, float max)
    {
        if (availableWidth <= 0f || availableHeight <= 0f) return max;
        return System.Math.Max(min, System.Math.Min(max, availableHeight * width / availableWidth));
    }

    // The safe area (in pixels, from the bottom-left) as anchors from 0 to 1, for a full-screen
    // rect to keep its content clear of notches and rounded corners. A broken safe area (empty, or
    // a screen of no size) gives the whole screen.
    public static void SafeAnchors(float x, float y, float width, float height, float screenWidth, float screenHeight,
        out float minX, out float minY, out float maxX, out float maxY)
    {
        if (screenWidth <= 0f || screenHeight <= 0f || width <= 0f || height <= 0f)
        {
            minX = minY = 0f;
            maxX = maxY = 1f;
            return;
        }
        minX = Clamp01(x / screenWidth);
        minY = Clamp01(y / screenHeight);
        maxX = Clamp01((x + width) / screenWidth);
        maxY = Clamp01((y + height) / screenHeight);
        if (maxX <= minX) { minX = 0f; maxX = 1f; }
        if (maxY <= minY) { minY = 0f; maxY = 1f; }
    }

    // A window narrower than 3:2 or shorter than CompactHeight pixels
    public static bool IsCompact(float screenWidth, float screenHeight)
    {
        if (screenWidth <= 0f || screenHeight <= 0f) return false;
        return screenHeight < CompactHeight || screenWidth / screenHeight < CompactAspect;
    }

    // How many cards of at least minCard wide fit across width with spacing between, from 1 to max
    public static int Columns(float width, float minCard, float spacing, int max)
    {
        if (max < 1) max = 1;
        if (minCard <= 0f) return max;
        int columns = (int)((width + spacing) / (minCard + spacing));
        return columns < 1 ? 1 : columns > max ? max : columns;
    }

    // How far through the level the player is, 0 to 1
    // The profile badge's colour tier: blue below 10, bronze from 10, silver from 25, gold from 40, and
    // golden cap gold from the level the Golden Cap unlocks at
    public static int BadgeTier(int level) =>
        level >= Hats.UnlockLevel(Hats.GoldenCap) ? 4 : level >= 40 ? 3 : level >= 25 ? 2 : level >= 10 ? 1 : 0;

    private static readonly string[] BadgeTierNames = { "ROOKIE", "BRONZE", "SILVER", "GOLD", "GOLDEN CAP" };

    // The name of a BadgeTier, shown beside the level on the player profile
    public static string BadgeTierName(int tier) => BadgeTierNames[System.Math.Max(0, System.Math.Min(BadgeTierNames.Length - 1, tier))];

    public static float XpProgress(int xp, int level)
    {
        int needed = ProfileData.XpToNextLevel(level);
        if (needed <= 0) return 1f;
        return Clamp01((float)xp / needed);
    }

    // The next level that unlocks a hat or a face, or -1 once they're all unlocked
    public static int NextCosmeticUnlockLevel(int level)
    {
        int best = -1;
        int hat = Hats.NextUnlock(level);
        if (hat >= 0) best = Hats.UnlockLevel(hat);
        for (int face = 0; face < Faces.Count; face++)
        {
            if (Faces.IsExclusive(face)) continue;
            int at = Faces.UnlockLevel(face);
            if (at > level && (best < 0 || at < best)) best = at;
        }
        return best;
    }

    // The hat or face that unlocks there (a hat first when both do); false once they're all unlocked
    public static bool NextCosmetic(int level, out bool isHat, out int id)
    {
        isHat = false;
        id = -1;
        int next = NextCosmeticUnlockLevel(level);
        if (next < 0) return false;
        int hat = Hats.NextUnlock(level);
        if (hat >= 0 && Hats.UnlockLevel(hat) == next)
        {
            isHat = true;
            id = hat;
            return true;
        }
        for (int face = 0; face < Faces.Count; face++)
            if (!Faces.IsExclusive(face) && Faces.UnlockLevel(face) == next)
            {
                id = face;
                return true;
            }
        return false;
    }

    // XP still to earn before reaching a later level
    public static int XpUntilLevel(int level, int xp, int target)
    {
        int left = -xp;
        for (int at = level; at < target; at++) left += ProfileData.XpToNextLevel(at);
        return left > 0 ? left : 0;
    }

    public enum CosmeticTier { Common, Uncommon, Rare, Epic, Legendary, Prestige, Exclusive }

    public static CosmeticTier Rarity(int unlockLevel)
    {
        if (unlockLevel == Hats.Exclusive) return CosmeticTier.Exclusive;
        if (unlockLevel >= Hats.UnlockLevel(Hats.GoldenCap)) return CosmeticTier.Prestige;
        if (unlockLevel >= 40) return CosmeticTier.Legendary;
        if (unlockLevel >= 30) return CosmeticTier.Epic;
        if (unlockLevel >= 20) return CosmeticTier.Rare;
        if (unlockLevel >= 10) return CosmeticTier.Uncommon;
        return CosmeticTier.Common;
    }

    public static string RarityName(int level) => Rarity(level).ToString().ToUpperInvariant();

    public enum CardState { Available, Equipped, Locked }

    // A cosmetic card's lasting state (hover, focus, previewing and NEW are shown on top of it).
    // Locked wins: a locked item is never shown as equipped, and can only be previewed.
    public static CardState Cosmetic(bool unlocked, bool equipped)
    {
        if (!unlocked) return CardState.Locked;
        return equipped ? CardState.Equipped : CardState.Available;
    }

    // Whether choosing a card equips it (rather than only previewing it)
    public static bool CanEquip(bool unlocked) => unlocked;

    // A cosmetic unlocked since the player last looked (CustomizeMenu's NEW tag)
    public static bool IsNew(int unlockLevel, int seenLevel, int level) => unlockLevel > seenLevel && unlockLevel <= level;

    public static bool CosmeticVisible(int filter, bool unlocked, bool isNew, int unlockLevel)
    {
        switch (filter)
        {
            case 1: return unlocked;
            case 2: return !unlocked;
            case 3: return unlocked && isNew;
            case 4: return unlockLevel == Hats.Exclusive;
            case 5: return (int)Rarity(unlockLevel) >= (int)CosmeticTier.Rare;
            default: return true;
        }
    }

    // Moving between tabs with the shoulder buttons wraps round
    public static int StepTab(int current, int delta, int count)
    {
        if (count <= 0) return 0;
        int next = (current + delta) % count;
        return next < 0 ? next + count : next;
    }

    private static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;
}
