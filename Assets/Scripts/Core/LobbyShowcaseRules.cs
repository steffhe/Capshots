// Pure presentation rules shared by the lobby protocol and the hangar. Actions are never input
// to gameplay simulation. Six visible drones per page keep the rendering cost bounded in large rooms.
public static class LobbyShowcaseRules
{
    public const int PageSize = 6;
    public const int Jump = 1, Crouch = 2, Fire = 3, Cheer = 4;
    public const float ActionInterval = .45f, AimInterval = .25f;
    public static bool ValidAim(int value) => value >= -8 && value <= 8;
    public static int QuantizeAim(float value) => float.IsNaN(value) ? 0 : (int)System.Math.Round(System.Math.Max(-1f, System.Math.Min(1f, value)) * 8f);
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
    // Three to six drones stand in two rows (2 + 1, 2 + 2, 3 + 2, 3 + 3: the front row takes the
    // extra drone when the count is odd, so rows of two fill before rows of three), so each one is framed larger. Formation indices are row-major: the front row first,
    // each row left to right.
    public static bool TwoRows(int count) => count >= 3;
    public static int FrontRowCount(int count) => TwoRows(count) ? (count + 1) / 2 : count;
    public static int FormationRow(int formation, int count) => TwoRows(count) && formation >= FrontRowCount(count) ? 1 : 0;
    // Place ranked drones column by column (front, then back), so rank 0 is front left and a team
    // ordered BLUE first keeps its own column.
    public static int RowFormation(int rank, int count)
    {
        if (!TwoRows(count) || rank < 0 || rank >= count) return rank;
        int column = rank / 2;
        return rank % 2 == 0 ? column : FrontRowCount(count) + column;
    }
    // Local player first, then the others in roster order.
    public static int LocalFirstRank(int slot, int count, int localSlot)
    {
        if (localSlot < 0 || localSlot >= count || slot < 0 || slot >= count) return slot;
        return slot == localSlot ? 0 : slot < localSlot ? slot + 1 : slot;
    }
    // Team modes use two rows only when one side has an even count, so it fills whole columns and
    // the sides never share one. Returns the team that stands on the left (BLUE unless only RED is
    // even), or -1 for a single row (BLUE left, RED right), e.g. 3 v 3 or an unassigned drone.
    public static int TeamRowsLeft(int count, int[] keys)
    {
        if (!TwoRows(count) || keys == null || keys.Length < count) return -1;
        int blue = 0, red = 0;
        for (int i = 0; i < count; i++)
        {
            if (keys[i] == 0) blue++;
            else if (keys[i] == 1) red++;
        }
        if (blue + red != count) return -1;
        return blue % 2 == 0 ? 0 : red % 2 == 0 ? 1 : -1;
    }
    // Front-row spacing in two rows: wide enough for back drones to show in its gaps.
    public const float RowGap = 2.0f;
    // A pad's x in two rows (front gaps of 'gap'): a back row one shorter sits in the front gaps; a
    // back pair spreads half a gap outside the front pair; a back three sits half a gap right of the
    // front three. Both rows share one frame, centred on the whole formation.
    public static float RowSlotX(int formation, int count, float gap)
    {
        if (!TwoRows(count)) return SlotX(formation, count, gap);
        int front = FrontRowCount(count), back = count - front;
        float x = formation < front ? formation * gap : BackOffset(formation - front, front, back) * gap;
        float min = 0f, max = (front - 1) * gap;
        for (int k = 0; k < back; k++)
        {
            min = System.Math.Min(min, BackOffset(k, front, back) * gap);
            max = System.Math.Max(max, BackOffset(k, front, back) * gap);
        }
        return x - (min + max) * .5f;
    }
    // A back drone's position in front-gap units, measured from the first front drone.
    public static float BackOffset(int index, int front, int back) =>
        back == front - 1 ? index + .5f : front == 2 ? (index == 0 ? -.5f : 1.5f) : index + .5f;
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
    public static bool ValidAction(int action) => action >= Jump && action <= Cheer;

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
