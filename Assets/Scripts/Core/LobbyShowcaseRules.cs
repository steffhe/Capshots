// Pure presentation rules shared by the lobby protocol and the hangar. Actions are never input
// to gameplay simulation. Nine visible drones per page keep the rendering cost bounded in large rooms.
public static class LobbyShowcaseRules
{
    public const int PageSize = 9;
    public const int Jump = 1, Crouch = 2, Fire = 3, Cheer = 4;
    // A chosen hand gesture: EmoteBase + its HandVariants.Gesture number
    public const int EmoteBase = 5;
    public const float ActionInterval = .45f, AimInterval = .1f;
    // A held trigger repeats the fire action about every ActionInterval (the host allows 20% slack);
    // allow for the roster publish (.1-.2 s) and jitter.
    public const float HeldFireWindow = ActionInterval + .35f;
    // Aim is sent up to ten times a second in AimSteps steps each way (one byte per axis).
    public const int AimSteps = 32;
    public static bool ValidAim(int value) => value >= -AimSteps && value <= AimSteps;
    public static int QuantizeAim(float value) => float.IsNaN(value) ? 0 : (int)System.Math.Round(System.Math.Max(-1f, System.Math.Min(1f, value)) * AimSteps);
    // Put the local player at the middle (left-middle for an even count), preserving the
    // other players' relative order and keeping each pad assigned exactly once.
    public static int FormationIndex(int slot, int count, int localSlot)
    {
        if (localSlot < 0 || localSlot >= count || slot < 0 || slot >= count) return slot;
        int center = (count - 1) / 2;
        if (slot == localSlot) return center;
        int order = slot < localSlot ? slot : slot - 1;
        return order >= center ? order + 1 : order;
    }
    // Team sides: order pads by key (team 0, team 1, then 2 for no team or an open pad), keeping
    // roster order within a key, so each team stands together.
    public static int TeamFormationIndex(int slot, int count, int[] keys)
    {
        if (keys == null || slot < 0 || slot >= count || slot >= keys.Length) return slot;
        int rank = 0;
        for (int j = 0; j < count && j < keys.Length; j++)
            if (keys[j] < keys[slot] || (keys[j] == keys[slot] && j < slot)) rank++;
        return rank;
    }
    // Three to nine drones stand in two staggered rows, the back row in or just outside the front
    // row's gaps so every drone shows between the ones ahead: 2 + 1, 2 + 2, 3 + 2, 4 + 2, 4 + 3,
    // 4 + 4, 5 + 4. Drones fill column by column (front, back, next front...) while the back row has
    // room, so rank 0 is front left and a team ordered BLUE first keeps its own columns. Formation
    // indices are row-major: the front row first, each row left to right (its index within the row
    // is its column).
    public static bool TwoRows(int count) => count >= 3;
    public static int RowCount(int count) => TwoRows(count) ? 2 : 1;
    public static int FrontRowCount(int count) => !TwoRows(count) ? System.Math.Max(0, count) : count == 6 ? 4 : (count + 1) / 2;
    public static int RowLength(int row, int count)
    {
        if (count <= 0 || row < 0 || row >= RowCount(count)) return 0;
        return row == 0 ? FrontRowCount(count) : count - FrontRowCount(count);
    }
    public static int RowStart(int row, int count) => row <= 0 ? 0 : FrontRowCount(count);
    public static int FormationRow(int formation, int count) => TwoRows(count) && formation >= FrontRowCount(count) ? 1 : 0;
    public static int RowFormation(int rank, int count)
    {
        if (!TwoRows(count) || rank < 0 || rank >= count) return rank;
        int front = FrontRowCount(count), back = count - front;
        if (rank < 2 * back) return rank % 2 == 0 ? rank / 2 : front + rank / 2;
        return back + rank - 2 * back;
    }
    // Local player first, then the others in roster order.
    public static int LocalFirstRank(int slot, int count, int localSlot)
    {
        if (localSlot < 0 || localSlot >= count || slot < 0 || slot >= count) return slot;
        return slot == localSlot ? 0 : slot < localSlot ? slot + 1 : slot;
    }
    // Front-row spacing in rows: the drones behind show in its gaps.
    public const float RowGap = 1.9f; // just over a pad's width (1.83), so front pads never touch
    // The back row stands well behind the front one and the camera rises and tilts down (degrees, on
    // top of the lobby angle) so the back row shows above the front. Three drones keep the deep, gentle
    // shot; four or more stand closer so the back row is framed larger, with a little more tilt from five.
    public static float BackRowDepth(int count) => count <= 3 ? 3.6f : 2.6f;
    public static float RowTilt(int count, bool rows) => !rows || !TwoRows(count) ? 0f : count >= 5 ? 14f : 11f;
    // A back drone's position in front-gap units from the first front drone, symmetric about the
    // front row: a back row one shorter sits in the front gaps (2 + 1, 3 + 2, 4 + 3, 5 + 4); an equal
    // row or one two shorter leaves the middle free and steps each half half a gap outwards (2 + 2,
    // 4 + 4 outside the front ends; 4 + 2 in the outer gaps), so no back drone hides behind a front one.
    public static float BackOffset(int index, int front, int back)
    {
        float offset = (front - back) * .5f + index;
        if ((front - back) % 2 == 0) offset += index < back / 2 ? -.5f : .5f;
        return offset;
    }
    // Team two rows: each back drone stays on its own side of its column (the left team half a gap
    // left, everyone else half a gap right). A column shared by two sides has the left side in front
    // and the next side behind it, so that back drone stands in the gap towards its own side.
    public static float TeamBackOffset(int column, bool leftTeam) => column + (leftTeam ? -.5f : .5f);
    // A drone's x in front-gap units: the front row stands on the columns, the back row in or beside
    // the front gaps (BackOffset), so it shows between the drones ahead.
    public static float RowOffset(int formation, int count)
    {
        int row = FormationRow(formation, count), column = formation - RowStart(row, count);
        return row == 1 ? BackOffset(column, RowLength(0, count), RowLength(1, count)) : column;
    }
    // A pad's x in rows (front gaps of 'gap'), using 'offsets' (front-gap units per formation index)
    // when given, otherwise RowOffset. All rows share one frame, centred on the whole formation.
    public static float RowSlotX(int formation, int count, float gap, float[] offsets = null)
    {
        if (!TwoRows(count)) return SlotX(formation, count, gap);
        float min = float.MaxValue, max = float.MinValue;
        for (int f = 0; f < count; f++)
        {
            min = System.Math.Min(min, Offset(f));
            max = System.Math.Max(max, Offset(f));
        }
        return (Offset(formation) - (min + max) * .5f) * gap;

        float Offset(int f) => offsets != null && f < offsets.Length ? offsets[f] : RowOffset(f, count);
    }
    public static float FormationDepth(int formation, int count, bool local)
    {
        if (count <= 1) return 0f;
        if (local) return -.32f;
        // Stagger the outer bays behind the hero, leaving clear silhouettes.
        return count >= 3 && (formation == 0 || formation == count-1) ? .42f : .12f;
    }
    public static float FormationScale(bool local, int occupied) => local && occupied > 1 ? 1.08f : occupied > 1 ? .98f : 1f;

    public const float JumpSpeed=4.6f, JumpGravity=15f, RecoilDegrees=6f, RecoilReturn=36f, CrouchDrop=.13f;
    public static float JumpDuration=>2f*JumpSpeed/JumpGravity;
    public static float JumpVelocity(float age)=>age<0f||age>=JumpDuration?0f:JumpSpeed-JumpGravity*age;
    public static float ShotInterval(float fireRate)=>System.Math.Max(.06f,fireRate);
    public static float AdvanceRecoil(float recoil,float dt)=>System.Math.Max(0f,recoil-RecoilReturn*System.Math.Max(0f,dt));
    public static float JumpHeight(float age) => age<0f?0f:System.Math.Max(0f,JumpSpeed*age-.5f*JumpGravity*age*age);
    public static float JumpApex => JumpSpeed*JumpSpeed/(2f*JumpGravity);
    public static float JumpTravel(float available) => System.Math.Max(0f,System.Math.Min(1f,available/JumpApex));
    // Counters allow a snapshot to carry all kinds of action even if multiple
    // requests were accepted between publication ticks. Skip old history on bind.
    public static int PoseChanges(int oldJump,int oldFire,int oldCheer,int jump,int fire,int cheer)
        => (jump>oldJump?1:0)|(fire>oldFire?2:0)|(cheer>oldCheer?4:0);

    public static int PageForActor(int index) => System.Math.Max(0,index)/PageSize;
    public static bool ValidAction(int action) => action >= Jump && action < EmoteBase + HandVariants.Gestures;
    public static bool IsEmote(int action) => action >= EmoteBase && action < EmoteBase + HandVariants.Gestures;

    public static bool NextCrouch(bool crouched, int action) =>
        action == Jump ? false : action == Crouch ? !crouched : crouched;

    public static int PageCount(int capacity) =>
        System.Math.Max(1, (System.Math.Max(0, capacity) + PageSize - 1) / PageSize);

    public static int WrapPage(int page, int capacity)
    {
        int count = PageCount(capacity);
        return ((page % count) + count) % count;
    }

    public static int SlotsOnPage(int first, int capacity) =>
        System.Math.Max(0, System.Math.Min(PageSize, capacity - first));

    public static float SlotX(int slot, int slots, float spacing) =>
        (slot - (slots - 1) * .5f) * spacing;
}
