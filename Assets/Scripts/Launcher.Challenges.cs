using UnityEngine;
using UnityEngine.UI;

// The front page's challenges card (under the profile card, top right, with an accent stripe and a
// NEW badge the first time a day's set is shown): how
// many are done, today's three daily challenges and this week's one with their progress and XP,
// when they reset. Lifetime stats live in the career panel.
// Also the REJOIN card at the top of the column after a dropped connection, a refresh or a restart
// (NetworkSession.PendingRejoin).
// Menu only; the progress is counted in a match by Manager.Challenges.cs.
public partial class Launcher
{
    private RectTransform challengesCard;
    private Text[] challengeTitles;
    private Text[] challengeCounts;
    private RectTransform[] challengeFills;
    private Text challengeReset;
    private Text challengeHeading;
    // A gold NEW badge on the card while a daily set not seen before is showing (until the home page
    // is left), remembered by its day in PlayerPrefs
    private Image challengesNewTag;
    private bool challengesNew;
    private const string ChallengesSeenKey = "challenges.seenDay";
    private Button rejoinButton;

    private const float ChallengeRowHeight = 48f, ChallengeHeaderHeight = 46f;

    private void BuildChallengesCard()
    {
        RectTransform chrome = MenuChrome();
        int rows = ChallengeRules.DailyCount + 1;
        float height = ChallengeHeaderHeight + rows * ChallengeRowHeight + 12f;
        Image card = UITheme.NewImage("Challenges Card", chrome, UITheme.Panel, UITheme.PanelRadius);
        UITheme.PanelChrome(card, false);
        challengesCard = card.rectTransform;
        UITheme.Place(challengesCard, new Vector2(1f, 1f), new Vector2(-32f, -ChallengesTop), new Vector2(ProfileCardWidth, height));

        // An accent stripe down the left edge, so the card stands out from the menu
        Image stripe = UITheme.NewImage("Accent Stripe", challengesCard, UITheme.Accent, 2f);
        stripe.rectTransform.anchorMin = new Vector2(0f, 0f);
        stripe.rectTransform.anchorMax = new Vector2(0f, 1f);
        stripe.rectTransform.offsetMin = new Vector2(0f, 10f);
        stripe.rectTransform.offsetMax = new Vector2(4f, -10f);

        challengeHeading = UITheme.NewText("Heading", challengesCard, UITheme.MenuHeadingSize, UITheme.AccentText, TextAnchor.MiddleLeft);
        challengeHeading.supportRichText = true;
        RowInset(challengeHeading.rectTransform, 12f, 26f, 18f, 115f);
        challengesNewTag = UITheme.NewTag(challengesCard, "NEW", UITheme.Reward, UITheme.AccentInk, new Vector2(1f, 1f), new Vector2(-14f, 8f));
        challengesNewTag.gameObject.SetActive(false);
        challengeReset = UITheme.NewText("Resets", challengesCard, UITheme.MenuCaptionSize, UITheme.MutedText, TextAnchor.MiddleRight);
        RowInset(challengeReset.rectTransform, 12f, 26f, ProfileCardWidth - 115f, 16f);

        challengeTitles = new Text[rows];
        challengeCounts = new Text[rows];
        challengeFills = new RectTransform[rows];
        const float countLeft = ProfileCardWidth - 158f;
        for (int i = 0; i < rows; i++)
        {
            float top = ChallengeHeaderHeight + i * ChallengeRowHeight;
            Text title = UITheme.NewText("Title", challengesCard, UITheme.MenuBodySize, UITheme.TextColor, TextAnchor.MiddleLeft);
            title.supportRichText = true;
            RowInset(title.rectTransform, top, 24f, 18f, 16f);
            FitChallengeLine(title, 15);
            Text count = UITheme.NewText("Count", challengesCard, UITheme.MenuLabelSize, UITheme.MutedText, TextAnchor.MiddleRight);
            count.supportRichText = true;
            RowInset(count.rectTransform, top + 23f, 22f, countLeft, 16f);
            FitChallengeLine(count, 12);
            Image track = UITheme.NewImage("Track", challengesCard, UITheme.Track, 4f);
            RowInset(track.rectTransform, top + 31f, 6f, 18f, ProfileCardWidth - countLeft + 12f);
            Image fill = UITheme.NewImage("Fill", track.transform, i < ChallengeRules.DailyCount ? UITheme.Accent : UITheme.Reward, 3f);
            UITheme.Stretch(fill.rectTransform);
            challengeTitles[i] = title;
            challengeCounts[i] = count;
            challengeFills[i] = fill.rectTransform;
        }

        RefreshChallengesCard();
    }

    private static void FitChallengeLine(Text text, int minSize)
    {
        text.horizontalOverflow = HorizontalWrapMode.Wrap;
        text.verticalOverflow = VerticalWrapMode.Truncate;
        text.resizeTextForBestFit = true;
        text.resizeTextMinSize = minSize;
        text.resizeTextMaxSize = text.fontSize;
    }

    // A strip hanging from the top (UITheme.Row) with left and right margins
    private static void RowInset(RectTransform rect, float top, float height, float left, float right)
    {
        UITheme.Row(rect, top, height);
        rect.offsetMin = new Vector2(left, rect.offsetMin.y);
        rect.offsetMax = new Vector2(-right, rect.offsetMax.y);
    }

    private void RefreshChallengesCard()
    {
        if (challengesCard == null) return;
        System.DateTime now = System.DateTime.UtcNow;
        if (myProfile.challenges == null || myProfile.challenges.day != ChallengeRules.DayNumber(now))
        {
            myProfile.PrepareChallenges(now);
            Data.SaveProfile(myProfile);
        }
        ChallengeProgress progress = myProfile.challenges;
        if (PlayerPrefs.GetInt(ChallengesSeenKey, -1) != progress.day)
        {
            challengesNew = true;
            PlayerPrefs.SetInt(ChallengesSeenKey, progress.day);
            PlayerPrefs.Save();
        }
        if (challengesNewTag != null) challengesNewTag.gameObject.SetActive(challengesNew);
        int completed = 0;
        for (int i = 0; i < challengeTitles.Length; i++)
        {
            bool weekly = i >= ChallengeRules.DailyCount;
            ChallengeDefinition c = weekly ? progress.Weekly : progress.Daily(i);
            int done = weekly ? progress.weeklyProgress : progress.dailyProgress[i];
            bool complete = done >= c.Target;
            if (complete) completed++;
            string tag = weekly ? $"<color={UITheme.Hex(UITheme.Reward)}>WEEKLY</color>  " : "";
            challengeTitles[i].text = tag + c.Title;
            challengeTitles[i].color = complete ? UITheme.Success : UITheme.TextColor;
            challengeCounts[i].text = complete ? "DONE" : $"{done}/{c.Target}  ·  <color={UITheme.Hex(UITheme.Reward)}>+{c.Xp} XP</color>";
            challengeFills[i].anchorMax = new Vector2(Mathf.Clamp01(done / (float)c.Target), 1f);
        }

        challengeHeading.text = $"CHALLENGES  <color={UITheme.Hex(completed == challengeTitles.Length ? UITheme.Success : UITheme.MutedText)}>{completed}/{challengeTitles.Length}</color>";

        int hours = Mathf.Max(0, Mathf.CeilToInt((float)(now.Date.AddDays(1) - now).TotalHours));
        challengeReset.text = $"NEW IN {hours}H";


    }

    // After a dropped connection, a refreshed page or a restart: back into the same match, while it's still on
    private void AddRejoinCard(Transform anchor, ref int index)
    {
        string code = NetworkSession.PendingRejoin;
        if (code == null) return;
        rejoinButton = HomeCard(anchor, ref index, "Rejoin Match", $"{(NetworkSession.RejoinAfterRestart ? "Your last match" : "Connection lost")}  ·  back into {code}", UITheme.ButtonStyle.Secondary, () => Rejoin(code), HomeCardHeight, UITheme.MenuHeadingSize, true);
    }

    private async void Rejoin(string code, bool automatic = false)
    {
        if (starting) return;
        starting = true;
        if (rejoinButton != null) { rejoinButton.gameObject.SetActive(false); RewireHomeNavigation(); }
        PrepareProfile();
        LoadingScreen.Show((automatic ? "RECONNECTING TO MATCH " : "REJOINING ") + code);
        Fusion.StartGameResult result;
        bool joined = false;
        NetworkSession.UseRegion(NetworkSession.RejoinRegion);
        try { result = await NetworkSession.JoinByCode(code, false); joined = result.Ok; }
        catch (System.OperationCanceledException) { return; }
        catch (System.Exception error) { Debug.LogException(error); NetworkSession.CancelPendingMenuConnection("RECONNECT FAILED"); return; }
        finally { NetworkSession.EndFriendJoin(joined); }
        starting = false;
        if (!result.Ok)
        {
            // Back in this player's own region, so the room list fills in again
            NetworkSession.JoinLobby();
            Debug.LogWarning($"Couldn't rejoin {code}: {result.ShutdownReason}");
            Telemetry.ConnectFailed("rejoin", result.ShutdownReason);
            if (NetworkSession.PendingRejoin != null && rejoinButton != null)
            {
                rejoinButton.gameObject.SetActive(true);
                RewireHomeNavigation();
            }
            LoadingScreen.Fail(result.ShutdownReason == Fusion.ShutdownReason.GameNotFound ? "THAT MATCH HAS ENDED" :
                automatic ? "RECONNECT FAILED / " + ConnectionFailure(result.ShutdownReason) :
                result.ShutdownReason == Fusion.ShutdownReason.GameIsFull ? "THAT MATCH IS FULL" :
                "COULD NOT REJOIN MATCH / " + ConnectionFailure(result.ShutdownReason));
        }
    }
}
