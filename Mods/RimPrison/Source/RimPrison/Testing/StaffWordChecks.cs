using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace RimPrison
{
    /// <summary>
    /// A word with an officer, and the officers who ask (<see cref="StaffWords"/>, gap analysis 8, item 5). Each check names what it fails without. The burnout ask: raised through the decision's own path when
    /// the warning is ignored, shown by the record's line and the Staff tab's tip, counted by the HUD, "Go" on or off, not lapsing by the clock and gone with the window (fails without the raise, the line or the
    /// lapse exemption). The burnout talk: a forced success ends the window (no resignation at the midnight, the control resigns), a failure spends the roll and closes the ask (not re-raised, not rolled twice, the
    /// officer resigns), a new burnout is a new roll. Praise: the memory and integrity once, refused the second time (checked by the refusal, not by a stack-limited thought), refused in the window, allowed
    /// again after the week, allowed on day zero for a never-used officer (fails without the -1 guards). The reprimand: offered only after a rise in the upheld count within the week, once for each rise, not after a
    /// complaint has faded, and the stale order says nothing is spent (fails without the rise tick or the count mark). The asks by their triggers: passed over by a "not now" and not by a timeout, the seventh
    /// night and not the eighth, back from an injury once for each case (the answer, the in-house recovery, the return), none for an ordinary arrival, none for an officer at home until they arrive and none after they
    /// leave again. Closing: a fired officer's ask, one rank for each officer, a word answering an ask (a day's word allowed once, the memory for being heard, none for a reprimand), what's-wrong naming the worst
    /// three causes. Who can be talked to. The paired job on real ticks: a patrolling guard stands for the talk and the word lands, a talk cut off by a forced job, by an alarm the officer would be sent to or by the officer going on
    /// leave says and spends nothing. Round 2: the word looked at again at the order and at the completion (the cooldown, the warden, the alarm, the own job), the injury request by the state of the case (no age
    /// limit, the old save's case spent, outranked is not spent, lapsed is, raised again by the hour, the hour's burnout over a lesser request), a new hire's praise, an ask the warden can answer, and the surfaces of
    /// a staff ask (the HUD, Intel's row, "Go"). The saveload plan's seed is at the end.
    /// </summary>
    public static partial class AutoTest
    {
        private static void SwFail(string check, string what) => problems0.Add($"staff word ({check}): {what}");

        private static void CheckStaffWord(Map map)
        {
            CheckSwBurnoutAsk(map);
            CheckSwBurnoutTalk(map);
            CheckSwPraise(map);
            CheckSwReprimand(map);
            CheckSwAsksByTrigger(map);
            CheckSwAskLifecycle(map);
            CheckSwWhatsWrong(map);
            CheckSwWhoCanBeSpokenTo(map);
            CheckSwAdmission(map);
            CheckSwBackAsk(map);
            CheckSwAskSurfaces(map);
        }

        /// <summary>The real staff put aside for a check that runs the midnight passes (a real officer in a burnout window would resign in it, a real upheld complaint would fade): their fields are put back by the rollback.</summary>
        private static void SwQuiet(Map map, Rollback r)
        {
            foreach (Pawn p in StaffCommute.AllStaff(map).ToList())
            {
                CompStaff sc = p.GetComp<CompStaff>();
                (int burnout, int upheld, int lastUpheld, int mark, int rise) = (sc.burnoutIgnoredTick, sc.complaintsUpheld, sc.lastUpheldTick, sc.upheldCountAtLastReprimand, sc.lastUpheldRiseTick);
                sc.burnoutIgnoredTick = -1;
                r.Add(() => (sc.burnoutIgnoredTick, sc.complaintsUpheld, sc.lastUpheldTick, sc.upheldCountAtLastReprimand, sc.lastUpheldRiseTick) = (burnout, upheld, lastUpheld, mark, rise));
            }
        }

        /// <summary>
        /// A made-up guard on site for a check that runs real ticks: <see cref="S31Guard"/> without its clock. S31Guard moves the clock on to day 10 (put back by the rollback), which for real ticks is a day change the
        /// game's midnight settlement runs through (the inmates with ten days to serve walk out; the rollback then sets the clock back, and the settlement runs once more): the compliance of the events run fell to 47%
        /// and 67% (staff-word-w2a, w2b) with the shuttle full of released inmates waiting in Holding through the night.
        /// </summary>
        private static Pawn SwTickedGuard(Map map, Rollback r)
        {
            Pawn p = ThrowawayStaff(map, r, RPSecurityDefOf.RP_Guard);
            S31Clean(p);
            return p;
        }

        /// <summary>The warden's letter on a guard whose warning was ignored, by the decision's own path (the ignore answer).</summary>
        private static void SwIgnoreWarning(Map map, Pawn guard)
        {
            ChoiceLetter_PrisonDecision letter = ChoiceLetter_PrisonDecision.Make("RP_Decision_Burnout", "x", "x", map, guard);
            letter.pawns.Add(guard);
            new BurnoutDecision().Choose(letter, map, 2);
        }

        /// <summary>The hour's pass of the requests with the raise for officers in a burnout window on (the rollback has it off).</summary>
        private static void SwHourly(Map map, PrisonMap pm)
        {
            StaffWords.HourlyRaiseOff = false;
            try
            {
                WardenAsks.Hourly(map, pm);
            }
            finally
            {
                StaffWords.HourlyRaiseOff = true;
            }
        }

        /// <summary>The word said as the job says it, the warden ready (the cooldown the last word started is not what a check about the next one is about; the checks of the cooldown set their own).</summary>
        private static string SwSay(Pawn w, Pawn officer, StaffWord kind)
        {
            w.GetComp<CompStaff>().wordReadyTick = -1;
            return StaffWords.Say(w, officer, kind);
        }

        private static StaffWordOption SwOption(Pawn w, Pawn officer, StaffWord kind) => StaffWords.Options(w, officer).FirstOrDefault(o => o.kind == kind);

        private static int Memories(Pawn p, ThoughtDef def) => p.needs?.mood?.thoughts.memories.Memories.Count(m => m.def == def) ?? 0;

        // ---- the burnout ask ----------------------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// An ignored burnout warning has the officer ask to see the warden at once (the decision's own path), with the days left; the record's line says "at risk tonight" under the line and the days of risk over it, the Staff tab's
        /// tip has the morale band and the line, the HUD counts the request and names them, "Go" is on for a ready warden and off for a cooldown, the request does not lapse by the clock and goes when the window does.
        /// Fails without the raise in <see cref="BurnoutDecision"/>, without <see cref="StaffWords.BurnoutLine"/>, or if the burnout request lapsed after a day.
        /// </summary>
        private static void CheckSwBurnoutAsk(Map map)
        {
            const string check = "burnout ask";
            Guarded("staff word: the burnout ask", map, r =>
            {
                var s = new WardenScene(map, r);
                SwQuiet(map, r);
                PrisonMap pm = AskIsolate(map);
                Pawn w = s.Warden();
                Pawn guard = S31Guard(map, r), control = S31Guard(map, r);
                CompStaff sc = guard.GetComp<CompStaff>();
                guard.needs.mood.CurLevel = 0.2f;
                control.needs.mood.CurLevel = 0.2f;
                int now = s.Now;
                SwIgnoreWarning(map, guard);
                if (WardenAsks.OfStaff(guard) is not { staffReason: StaffAskReason.Burnout } ask)
                {
                    SwFail(check, $"an officer left to sink did not ask to see the warden ({WardenAsks.Describe(pm)})");
                    return;
                }
                if (WardenAsks.OfStaff(control) != null || pm.asks.Count != 1) SwFail(check, $"a control with no burnout asked, or the queue is not one request ({WardenAsks.Describe(pm)})");
                // The record's line: at risk tonight under the line, the days of risk over it, nothing for a control.
                string risk = "RP_StaffBurnout_AtRisk".Translate().Resolve();
                if (StaffWords.BurnoutLine(guard, sc) != risk || !sc.StatusLines().Contains(risk)) SwFail(check, $"a guard at mood 0.2 in the window reads \"{StaffWords.BurnoutLine(guard, sc)}\" (\"{risk}\" expected, also in the record)");
                guard.needs.mood.CurLevel = 0.5f;
                string days = "RP_StaffBurnout_Days".Translate(StaffLives.BurnoutWindowDays).Resolve();
                if (StaffWords.BurnoutLine(guard, sc) != days) SwFail(check, $"a guard at mood 0.5 in the window reads \"{StaffWords.BurnoutLine(guard, sc)}\" (\"{days}\" expected)");
                if (StaffWords.BurnoutLine(control, control.GetComp<CompStaff>()) != null) SwFail(check, "a control with no burnout has a burnout line");
                guard.needs.mood.CurLevel = 0.2f;
                // The Staff tab's tip: the morale band and the line.
                string tip = StaffWords.RowTip(guard, sc), band = StaffWords.BandLabel(StaffMorale.Band(guard));
                if (!tip.Contains(band) || !tip.Contains(risk) || !tip.Contains(WardenAsks.ReasonText(map, guard, null, ask))) SwFail(check, $"the Staff tab's row tip lacks the band \"{band}\", the line or the request: \"{tip}\"");
                // The HUD: counted and named; Intel's row: the words and the hours from the countdown.
                (int count, string hudTip) = PrisonHUD.AsksLine(map);
                if (count != 1 || !hudTip.Contains(guard.LabelShort) || !hudTip.Contains(WardenAsks.ReasonText(map, guard, null, ask))) SwFail(check, $"the HUD counts {count} (1 expected), its tip \"{hudTip}\" does not name the officer and the reason");
                if (WardenAsks.HoursLeft(ask, guard, now) != StaffLives.BurnoutWindowDays * 24) SwFail(check, $"the request shows {WardenAsks.HoursLeft(ask, guard, now)} h left (the window's {StaffLives.BurnoutWindowDays * 24} expected)");
                // "Go": on for a ready warden, off with a reason for a cooldown or no warden.
                CompStaff wsc = w.GetComp<CompStaff>();
                wsc.wordReadyTick = -1;
                if (WardenAsks.GoUnready(w, ask, guard, null) is { } why) SwFail(check, $"\"Go\" was off for a ready warden - \"{why}\"");
                wsc.wordReadyTick = now + 2 * GenDate.TicksPerHour;
                if (WardenAsks.GoUnready(w, ask, guard, null) == null) SwFail(check, "\"Go\" was on while the word's cooldown runs");
                wsc.wordReadyTick = -1;
                if (WardenAsks.GoUnready(null, ask, guard, null) == null) SwFail(check, "\"Go\" was on with no warden");
                // A window with no letter (an old save's, a seeded one): the hour's pass raises the request, before any midnight pass.
                Pawn seeded = S31Guard(map, r);
                seeded.needs.mood.CurLevel = 0.2f;
                seeded.GetComp<CompStaff>().burnoutIgnoredTick = s.Now;
                WardenAsks.Hourly(map, pm);
                if (WardenAsks.OfStaff(seeded) != null) SwFail(check, "(premise) the hour's pass raised a request with its raise switched off");
                SwHourly(map, pm);
                if (WardenAsks.OfStaff(seeded) is not { staffReason: StaffAskReason.Burnout }) SwFail(check, $"an officer in a window with no letter had no request after the hour's pass ({WardenAsks.Describe(pm)})");
                pm.asks.RemoveAll(x => x.inmateId == seeded.thingIDNumber);
                seeded.GetComp<CompStaff>().burnoutIgnoredTick = -1;
                // Not by the clock: three days on the request stands (the hour keeps it), five days on the window is over and the hour drops it.
                int clock0 = Find.TickManager.TicksGame;
                r.Add(() => Find.TickManager.DebugSetTicksGame(clock0));
                Find.TickManager.DebugSetTicksGame(clock0 + 3 * GenDate.TicksPerDay);
                WardenAsks.Hourly(map, pm);
                if (WardenAsks.OfStaff(guard) == null) SwFail(check, "the burnout request lapsed by the clock inside the window");
                Find.TickManager.DebugSetTicksGame(clock0 + 5 * GenDate.TicksPerDay);
                WardenAsks.Hourly(map, pm);
                if (WardenAsks.OfStaff(guard) != null) SwFail(check, "the burnout request outlived its window");
                Find.TickManager.DebugSetTicksGame(clock0);
            });
        }

        // ---- the burnout talk ---------------------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// "What's wrong?" to an officer in the window rolls the warden's Social: a forced success ends the window (no resignation at the midnight, and the control at the same mood resigns), a failure says so, spends the
        /// roll and closes the request (not raised again by the arrival or the hour), the roll is not made twice for one burnout (the second word says so and the officer resigns), and a new burnout is a new roll and a
        /// new request. Also the chance's own formula. Fails without the burnout window ending on success, without the spent-roll test, or if the request does not close with the roll.
        /// </summary>
        private static void CheckSwBurnoutTalk(Map map)
        {
            const string check = "burnout talk";
            Guarded("staff word: the burnout talk", map, r =>
            {
                var s = new WardenScene(map, r);
                SwQuiet(map, r);
                PrisonMap pm = AskIsolate(map);
                Pawn w = s.Warden();
                StaffWords.ForcedTalk = null;
                r.Add(() => StaffWords.ForcedTalk = null);
                // The chance: 0.25 + Social x 0.05, at most 0.85.
                SkillRecord social = w.skills.GetSkill(SkillDefOf.Social);
                int level0 = social.Level;
                r.Add(() => social.Level = level0);
                // A real warden: the post is on them and the work-type patch has shut their work tab (which makes vanilla read their Social as 0 whatever it is).
                if (!WardenSystem.IsWarden(w)) SwFail(check, "the check's warden is not the warden (the check's setup)");
                if (!social.TotallyDisabled) SwFail(check, "the warden's Social skill is not read as disabled by the work-type patch (the check does not cover the patch)");
                // The warden the scene picked may have a Social-disabling story of their own (a random backstory): made capable first, so that the levels below are the capable warden's.
                BackstoryDef childhood0 = w.story.Childhood, adulthood0 = w.story.Adulthood;
                r.Add(() =>
                {
                    if (childhood0 != null) w.story.Childhood = childhood0;
                    w.story.Adulthood = adulthood0;
                });
                if (childhood0 != null && (childhood0.workDisables & WorkTags.Social) != WorkTags.None)
                    w.story.Childhood = DefDatabase<BackstoryDef>.AllDefsListForReading.FirstOrDefault(b => b.slot == BackstorySlot.Childhood && (b.workDisables & WorkTags.Social) == WorkTags.None) ?? childhood0;
                if (adulthood0 != null && (adulthood0.workDisables & WorkTags.Social) != WorkTags.None)
                    w.story.Adulthood = DefDatabase<BackstoryDef>.AllDefsListForReading.FirstOrDefault(b => b.slot == BackstorySlot.Adulthood && (b.workDisables & WorkTags.Social) == WorkTags.None) ?? adulthood0;
                if (StaffWords.IncapableOfSocial(w)) SwFail(check, "the check's warden is still incapable of Social by a trait or a gene after the backstories were made capable: the capable levels cannot be checked");
                // (Aptitudes count as in the skill: seeded, so that they are not zero.)
                System.Reflection.FieldInfo aptitudeField = AccessTools.Field(typeof(SkillRecord), "aptitudeCached");
                if (aptitudeField == null) SwFail(check, "SkillRecord has no aptitudeCached field to seed the aptitude with (the game changed: the check's seed must follow)");
                r.Add(() => social.DirtyAptitudes());
                foreach (int aptitude in new[] { 0, 2 })
                {
                    aptitudeField?.SetValue(social, (int?)aptitude);
                    foreach (int level in new[] { 0, 6, 20 })
                    {
                        social.Level = level;
                        float expected = Mathf.Min(StaffWords.TalkMax, StaffWords.TalkBase + StaffWords.TalkPerSocial * Mathf.Clamp(level + aptitude, 0, 20));
                        if (Mathf.Abs(StaffWords.TalkChance(w) - expected) > 0.001f) SwFail(check, $"Social {level} with aptitude {aptitude} talks round at {StaffWords.TalkChance(w)} ({expected} expected; the skill reads {social.Level}, aptitude {social.Aptitude}, disabled {social.TotallyDisabled}, story incapable {StaffWords.IncapableOfSocial(w)})");
                    }
                }
                // A warden who is incapable of Social themselves (a backstory that disables the Social work tag, as vanilla has it: the skill def has no tags) talks at the base chance whatever their level and aptitude.
                BackstoryDef incapable = DefDatabase<BackstoryDef>.AllDefsListForReading.FirstOrDefault(b => b.slot == BackstorySlot.Adulthood && (b.workDisables & WorkTags.Social) != WorkTags.None);
                if (incapable == null) SwFail(check, "no adulthood backstory in the game disables Social: the incapable warden cannot be made");
                else
                {
                    w.story.Adulthood = incapable;
                    social.Level = 20;
                    aptitudeField?.SetValue(social, (int?)2);
                    if (!StaffWords.IncapableOfSocial(w)) SwFail(check, "the warden given a Social-disabling backstory is not incapable of Social (the check's setup)");
                    else if (Mathf.Abs(StaffWords.TalkChance(w) - StaffWords.TalkBase) > 0.001f) SwFail(check, $"a warden incapable of Social (level 20, aptitude 2) talks round at {StaffWords.TalkChance(w)} (the base {StaffWords.TalkBase} expected)");
                    w.story.Adulthood = adulthood0;
                }
                aptitudeField?.SetValue(social, (int?)0);
                social.Level = 6;

                Pawn talked = S31Guard(map, r), control = S31Guard(map, r);
                foreach (Pawn p in new[] { talked, control }) p.needs.mood.CurLevel = 0.2f;
                CompStaff tsc = talked.GetComp<CompStaff>(), csc = control.GetComp<CompStaff>();
                SwIgnoreWarning(map, talked);
                SwIgnoreWarning(map, control);
                // (Both asked: the word to one closes its own request and not the other's.)
                if (WardenAsks.OfStaff(talked) == null || WardenAsks.OfStaff(control) == null) SwFail(check, "the two officers in the window did not both ask");
                // A praise leaves the burnout request open (it is refused in the window anyway).
                StaffWords.ForcedTalk = true;
                string line = SwSay(w, talked, StaffWord.WhatsWrong);
                if (line == null || !line.Contains("RP_StaffWord_WrongWon".Translate(talked.LabelShort).Resolve())) SwFail(check, $"a forced success did not say the officer was talked round (\"{line}\")");
                if (tsc.burnoutIgnoredTick != -1 || StaffWords.InBurnoutWindow(tsc)) SwFail(check, $"a talk that won left the window open (ignored {tsc.burnoutIgnoredTick})");
                if (tsc.burnoutTalkedTick != s.Now || tsc.wardenWordTick != s.Now) SwFail(check, $"the talk's ticks were not written (talked {tsc.burnoutTalkedTick}, word {tsc.wardenWordTick}, now {s.Now})");
                if (WardenAsks.OfStaff(talked) != null || WardenAsks.OfStaff(control) == null) SwFail(check, "the talk did not close its own request, or closed the other's");
                if (!HodHas(talked, RPStaffLifeDefOf.RP_ManagementListened)) SwFail(check, "a talk that won gave no memory of being listened to");
                if (HodHas(talked, RPStaffWordDefOf.RP_HeardByWarden)) SwFail(check, "an officer in the window was given the memory of being heard (a word is not a cure)");
                // The midnight: the talked-round officer stays, the control resigns.
                StaffLives.Daily(map);
                if (tsc.role == null) SwFail(check, "an officer talked round resigned at the midnight");
                if (csc.role != null) SwFail(check, "the control left to sink at mood 0.2 did not resign at the midnight (the check proves nothing)");

                // A failure: says so, spends the roll, closes the request, is not raised again, and the second word makes no roll.
                Pawn failed = S31Guard(map, r);
                failed.needs.mood.CurLevel = 0.2f;
                CompStaff fsc = failed.GetComp<CompStaff>();
                SwIgnoreWarning(map, failed);
                StaffWords.ForcedTalk = false;
                line = SwSay(w, failed, StaffWord.WhatsWrong);
                if (line == null || !line.Contains("RP_StaffWord_WrongFailed".Translate(failed.LabelShort).Resolve())) SwFail(check, $"a forced failure did not say so (\"{line}\")");
                if (!StaffWords.InBurnoutWindow(fsc) || !StaffWords.RollSpent(fsc)) SwFail(check, $"a failed talk ended the window or left the roll unspent (ignored {fsc.burnoutIgnoredTick}, talked {fsc.burnoutTalkedTick})");
                if (WardenAsks.OfStaff(failed) != null) SwFail(check, "a failed talk left the request open");
                StaffWords.Notify_Arrived(failed, fsc);
                SwHourly(map, pm);
                if (WardenAsks.OfStaff(failed) != null) SwFail(check, "the request was raised again after a failed roll");
                int clock0 = Find.TickManager.TicksGame;
                r.Add(() => Find.TickManager.DebugSetTicksGame(clock0));
                Find.TickManager.DebugSetTicksGame(clock0 + GenDate.TicksPerDay + GenDate.TicksPerHour);
                StaffWords.ForcedTalk = true;
                if (SwOption(w, failed, StaffWord.WhatsWrong) is not { disabled: null }) SwFail(check, "the word was not on offer a day after the failed talk");
                line = SwSay(w, failed, StaffWord.WhatsWrong);
                if (line == null || !line.Contains("RP_StaffWord_WrongSpent".Translate(failed.LabelShort).Resolve()) || !StaffWords.InBurnoutWindow(fsc)) SwFail(check, $"a second try on the same burnout rolled again or said nothing of it (\"{line}\", window {StaffWords.InBurnoutWindow(fsc)})");
                StaffLives.Daily(map);
                if (fsc.role != null) SwFail(check, "an officer whose one try failed did not resign at the midnight");

                // A new burnout is a new roll and a new request (the first officer's, a day on).
                tsc.burnoutIgnoredTick = Find.TickManager.TicksGame;
                if (StaffWords.RollSpent(tsc)) SwFail(check, "a new burnout found the old roll spent");
                if (tsc.role != null)
                {
                    StaffWords.Notify_BurnoutWindow(talked, tsc);
                    if (WardenAsks.OfStaff(talked) is not { staffReason: StaffAskReason.Burnout }) SwFail(check, "a new burnout raised no request");
                }
                Find.TickManager.DebugSetTicksGame(clock0);
            });
        }

        // ---- praise -------------------------------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// Praise gives its memory and a point of integrity and starts the week; the second is refused (the refusal is what is checked: a memory that is stack-limited could not tell), it is refused in the burnout window
        /// and allowed after the week; a never-used officer can be praised on day zero (the clock set to 5). Fails without the week's test, the window's refusal, or the -1 guards.
        /// </summary>
        private static void CheckSwPraise(Map map)
        {
            const string check = "praise";
            Guarded("staff word: praise", map, r =>
            {
                var s = new WardenScene(map, r);
                AskIsolate(map);
                Pawn w = s.Warden();
                CompStaff wsc = w.GetComp<CompStaff>();
                Pawn guard = S31Guard(map, r);
                CompStaff sc = guard.GetComp<CompStaff>();
                sc.integrity = 50f;
                int now = s.Now;
                if (SwOption(w, guard, StaffWord.Praise) is not { disabled: null }) SwFail(check, $"praise was not on offer to an officer never praised ({SwOption(w, guard, StaffWord.Praise).disabled})");
                string line = SwSay(w, guard, StaffWord.Praise);
                if (line == null || Memories(guard, RPStaffWordDefOf.RP_PraisedByWarden) != 1 || Mathf.Abs(sc.integrity - 51f) > 0.01f || sc.praiseTick != now || sc.wardenWordTick != now)
                    SwFail(check, $"praise left memory {Memories(guard, RPStaffWordDefOf.RP_PraisedByWarden)} (1 expected), integrity {sc.integrity} (51), praise tick {sc.praiseTick}, word tick {sc.wardenWordTick} (both {now})");
                if (wsc.wordReadyTick != now + WardenSystem.WordCooldownHours * GenDate.TicksPerHour) SwFail(check, $"the word's cooldown was {wsc.wordReadyTick - now} ticks (3 hours expected)");
                // Twice in a week: refused, and the memory is not given again (taken off first: a stack limit could not tell a refusal from a second one).
                guard.needs.mood.thoughts.memories.RemoveMemoriesOfDef(RPStaffWordDefOf.RP_PraisedByWarden);
                sc.wardenWordTick = -1;
                wsc.wordReadyTick = -1;
                StaffWordOption again = SwOption(w, guard, StaffWord.Praise);
                if (again.disabled == null) SwFail(check, "praise was on offer twice in a week");
                if (SwSay(w, guard, StaffWord.Praise) != null || Memories(guard, RPStaffWordDefOf.RP_PraisedByWarden) != 0 || Mathf.Abs(sc.integrity - 51f) > 0.01f || wsc.wordReadyTick != -1)
                    SwFail(check, $"a second praise in the week was said (memory {Memories(guard, RPStaffWordDefOf.RP_PraisedByWarden)}, integrity {sc.integrity}, cooldown {wsc.wordReadyTick})");
                // After the week it is on again.
                int clock0 = Find.TickManager.TicksGame;
                r.Add(() => Find.TickManager.DebugSetTicksGame(clock0));
                Find.TickManager.DebugSetTicksGame(clock0 + StaffWords.PraiseDays * GenDate.TicksPerDay + 1);
                if (SwOption(w, guard, StaffWord.Praise) is not { disabled: null }) SwFail(check, "praise was still refused after the week");
                Find.TickManager.DebugSetTicksGame(clock0);

                // A new hire (integrity not rolled yet: the hour's pass does it): the praise rolls it and gives the point (it was lost on them, the point and the week spent).
                Pawn hire = S31Guard(map, r);
                CompStaff hsc = hire.GetComp<CompStaff>();
                hsc.integrity = -1f;
                // (The roll is the existing one, drawn twice from the same seed: once to see what it gives, once inside the praise. The praise must leave that and the point.)
                const int hireSeed = 7311;
                Rand.PushState(hireSeed);
                float hireRoll = CorruptionSystem.RollIntegrity(hire);
                Rand.PopState();
                float hireExpected = Mathf.Min(100f, hireRoll + StaffWords.PraiseIntegrity);
                Rand.PushState(hireSeed);
                string hireSaid = SwSay(w, hire, StaffWord.Praise);
                Rand.PopState();
                if (hireSaid == null || Mathf.Abs(hsc.integrity - hireExpected) > 0.01f || hsc.praiseTick < 0) SwFail(check, $"praise to a new hire left integrity {hsc.integrity} ({hireExpected} expected: the roll {hireRoll} plus {StaffWords.PraiseIntegrity}), praise tick {hsc.praiseTick}");

                // In the burnout window: refused, with its own reason, and nothing given.
                Pawn sunk = S31Guard(map, r);
                CompStaff ssc = sunk.GetComp<CompStaff>();
                ssc.burnoutIgnoredTick = Find.TickManager.TicksGame;
                StaffWordOption inWindow = SwOption(w, sunk, StaffWord.Praise);
                if (inWindow.disabled != "RP_StaffWord_Why_Burnout".Translate(sunk.LabelShort).Resolve()) SwFail(check, $"praise in the burnout window said \"{inWindow.disabled}\" (the window's reason expected)");
                if (SwSay(w, sunk, StaffWord.Praise) != null || Memories(sunk, RPStaffWordDefOf.RP_PraisedByWarden) != 0) SwFail(check, "an officer in the burnout window was praised");

                // Day zero: the never-used ticks (-1) block nothing (the clock set to 5, the options only read).
                Pawn fresh = S31Guard(map, r);
                CompStaff fsc = fresh.GetComp<CompStaff>();
                if (fsc.wardenWordTick != -1 || fsc.praiseTick != -1) SwFail(check, "a new officer has a word or praise on record");
                Find.TickManager.DebugSetTicksGame(5);
                StaffWordOption dayZeroPraise = SwOption(w, fresh, StaffWord.Praise), dayZeroAsk = SwOption(w, fresh, StaffWord.WhatsWrong);
                Find.TickManager.DebugSetTicksGame(clock0);
                if (dayZeroPraise.disabled != null || dayZeroAsk.disabled != null) SwFail(check, $"a never-used officer could not be spoken to on day zero (praise \"{dayZeroPraise.disabled}\", what's wrong \"{dayZeroAsk.disabled}\")");
            });
        }

        // ---- the reprimand ------------------------------------------------------------------------------------------------------------------------------

        private static readonly System.Reflection.MethodInfo DisciplineMethod = AccessTools.Method(typeof(ComplaintSystem), "Discipline");

        /// <summary>An upheld complaint against the officer by the system's own path (a warning, then a day's pay): the count goes up and the rise is written.</summary>
        private static void SwUphold(Map map, Pawn officer) => DisciplineMethod.Invoke(null, new object[] { PrisonGame.Instance, map, officer, officer.GetComp<CompStaff>() });

        /// <summary>
        /// A reprimand is offered only after a rise in the upheld count within the week and not yet reprimanded: not with no complaint, offered after one, said (the memory, the count marked, the complaint's month of
        /// quiet a day earlier), not offered again, offered again after a second rise, not after the week, and not after a complaint has faded (the count is no higher than the mark, though the rise was recent). A
        /// stale order (the reprimand asked for with nothing to reprimand) says nothing and spends nothing. Fails without the rise tick, the count mark or the fade's clamp.
        /// </summary>
        private static void CheckSwReprimand(Map map)
        {
            const string check = "reprimand";
            Guarded("staff word: the reprimand", map, r =>
            {
                var s = new WardenScene(map, r);
                SwQuiet(map, r);
                AskIsolate(map);
                Pawn w = s.Warden();
                CompStaff wsc = w.GetComp<CompStaff>();
                Pawn guard = S31Guard(map, r);
                CompStaff sc = guard.GetComp<CompStaff>();
                int now = s.Now;
                if (SwOption(w, guard, StaffWord.Reprimand).label != null) SwFail(check, "a reprimand was on offer to an officer with no upheld complaint");
                // A stale order: nothing is said and nothing is spent.
                if (SwSay(w, guard, StaffWord.Reprimand) != null || wsc.wordReadyTick != -1 || sc.wardenWordTick != -1) SwFail(check, "a reprimand with nothing to reprimand was said or spent the cooldown");
                SwUphold(map, guard);
                if (sc.complaintsUpheld != 1 || sc.lastUpheldRiseTick != now) SwFail(check, $"an upheld complaint left count {sc.complaintsUpheld} and rise {sc.lastUpheldRiseTick} (1 and {now} expected)");
                if (SwOption(w, guard, StaffWord.Reprimand) is not { label: not null, disabled: null }) SwFail(check, "a reprimand was not on offer after an upheld complaint");
                int quietFrom = sc.lastUpheldTick;
                string line = SwSay(w, guard, StaffWord.Reprimand);
                if (line == null || Memories(guard, RPStaffWordDefOf.RP_ReprimandedByWarden) != 1 || sc.upheldCountAtLastReprimand != 1 || sc.lastUpheldTick != quietFrom - GenDate.TicksPerDay)
                    SwFail(check, $"the reprimand left memory {Memories(guard, RPStaffWordDefOf.RP_ReprimandedByWarden)}, mark {sc.upheldCountAtLastReprimand} (1), the complaint's quiet from {sc.lastUpheldTick} (a day before {quietFrom})");
                sc.wardenWordTick = -1;
                if (SwOption(w, guard, StaffWord.Reprimand).label != null) SwFail(check, "a reprimand was on offer twice for one complaint");
                // A second rise: offered again.
                SwUphold(map, guard);
                if (sc.complaintsUpheld != 2 || SwOption(w, guard, StaffWord.Reprimand).label == null) SwFail(check, "a second upheld complaint did not bring the reprimand back");
                // Not after the week.
                int clock0 = Find.TickManager.TicksGame;
                r.Add(() => Find.TickManager.DebugSetTicksGame(clock0));
                Find.TickManager.DebugSetTicksGame(clock0 + ComplaintSystem.ReprimandDays * GenDate.TicksPerDay + 1);
                if (SwOption(w, guard, StaffWord.Reprimand).label != null) SwFail(check, "a reprimand was on offer more than a week after the complaint");
                Find.TickManager.DebugSetTicksGame(clock0);

                // A complaint that has faded: the count falls to the mark, and a recent rise does not offer it again.
                Pawn faded = S31Guard(map, r);
                CompStaff dsc = faded.GetComp<CompStaff>();
                SwUphold(map, faded);
                dsc.lastUpheldTick = Find.TickManager.TicksGame - (ComplaintSystem.UpheldFadeDays + 1) * GenDate.TicksPerDay;
                ComplaintSystem.Daily(map);
                if (dsc.complaintsUpheld != 0) SwFail(check, $"the complaint did not fade (count {dsc.complaintsUpheld}): the check proves nothing");
                if (SwOption(w, faded, StaffWord.Reprimand).label != null) SwFail(check, "a reprimand was on offer for a complaint that had faded");
                // A fade that leaves a complaint on the record, never reprimanded: the count is still above the mark and the fade has just written its own tick, but the rise was long ago - no reprimand (a test of the
                // week on the fade's tick, or of the count alone, would offer it).
                Pawn leftOne = S31Guard(map, r);
                CompStaff osc = leftOne.GetComp<CompStaff>();
                SwUphold(map, leftOne);
                SwUphold(map, leftOne);
                osc.lastUpheldRiseTick = Find.TickManager.TicksGame - 20 * GenDate.TicksPerDay;
                osc.lastUpheldTick = Find.TickManager.TicksGame - (ComplaintSystem.UpheldFadeDays + 1) * GenDate.TicksPerDay;
                ComplaintSystem.Daily(map);
                if (osc.complaintsUpheld != 1 || osc.lastUpheldTick != Find.TickManager.TicksGame || osc.upheldCountAtLastReprimand != 0) SwFail(check, $"(premise) the fade left count {osc.complaintsUpheld} (1), its own tick {osc.lastUpheldTick} (now {Find.TickManager.TicksGame}), mark {osc.upheldCountAtLastReprimand} (0)");
                if (SwOption(w, leftOne, StaffWord.Reprimand).label != null) SwFail(check, "a reprimand was on offer a fortnight after the complaint, on the strength of the fade's own tick");
                // The mark follows the count down: a complaint after a fade is a new rise and can be reprimanded.
                Pawn marked = S31Guard(map, r);
                CompStaff msc = marked.GetComp<CompStaff>();
                SwUphold(map, marked);
                SwSay(w, marked, StaffWord.Reprimand);
                msc.lastUpheldTick = Find.TickManager.TicksGame - (ComplaintSystem.UpheldFadeDays + 1) * GenDate.TicksPerDay;
                ComplaintSystem.Daily(map);
                if (msc.upheldCountAtLastReprimand != 0) SwFail(check, $"the reprimand's mark did not fall with the count ({msc.upheldCountAtLastReprimand})");
                msc.wardenWordTick = -1;
                SwUphold(map, marked);
                if (SwOption(w, marked, StaffWord.Reprimand).label == null) SwFail(check, "a complaint upheld after an old one faded could not be reprimanded");
            });
        }

        // ---- the asks by their triggers -----------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// Each ask by its own trigger and once: passed over by the warden's "not now" and not by a letter that timed out; the run of nights on the seventh night and not on the eighth; back from an injury - not while
        /// the case is unanswered, not while the injury leave runs, once the leave ends in-house (the return), not twice for the case, once at the answer "back on the next shift"; an officer with no case asks nothing
        /// on an ordinary arrival; an officer at home asks nothing and asks when they come in, and not any more once they are home again. Fails without the call at each trigger, without the exactness of the seventh night or
        /// without <see cref="InjuryCase.askedBack"/>.
        /// </summary>
        private static void CheckSwAsksByTrigger(Map map)
        {
            const string check = "triggers";
            Guarded("staff word: the asks by their triggers", map, r =>
            {
                var s = new WardenScene(map, r);
                HodBegin(r);
                PrisonMap pm = AskIsolate(map);
                PrisonGame g = PrisonGame.Instance;

                // Passed over: the "not now" asks, a letter that timed out does not.
                Pawn timedOut = S31Guard(map, r), passed = S31Guard(map, r);
                int now = s.Now;
                ChoiceLetter_PrisonDecision late = StaffLives.Ask("RP_Decision_Promotion", timedOut, "x", "x", 24), prompt = StaffLives.Ask("RP_Decision_Promotion", passed, "x", "x", 24);
                foreach (ChoiceLetter_PrisonDecision l in new[] { late, prompt })
                {
                    l.amount = 1;
                    l.map = map;
                }
                int clock0 = Find.TickManager.TicksGame;
                Find.TickManager.DebugSetTicksGame(clock0 + 25 * GenDate.TicksPerHour);
                late.answered = true;
                bool timedOutPremise = late.TimeoutPassed;
                PrisonDecisions.Choose(late, 1);
                Find.TickManager.DebugSetTicksGame(clock0);
                if (!timedOutPremise) SwFail(check, "(premise) the letter did not time out");
                if (WardenAsks.OfStaff(timedOut) != null) SwFail(check, "an officer whose promotion letter timed out asked to see the warden");
                prompt.answered = true;
                PrisonDecisions.Choose(prompt, 1);
                if (WardenAsks.OfStaff(passed) is not { staffReason: StaffAskReason.PassedOver }) SwFail(check, $"an officer the warden said \"not now\" to did not ask ({WardenAsks.Describe(pm)})");
                pm.asks.Clear();

                // The run of nights: the seventh asks, the eighth does not.
                Pawn night = S31Guard(map, r);
                CompStaff nsc = night.GetComp<CompStaff>();
                int day = Ledger.CurrentDay;
                (nsc.nightShift, nsc.nightsRun, nsc.lastNightDay) = (true, Roster.NightsAgainAfter - 2, day - 1);
                ShiftSystem.TallyNight(night, nsc, day);
                if (nsc.nightsRun != Roster.NightsAgainAfter - 1 || WardenAsks.OfStaff(night) != null) SwFail(check, $"the {nsc.nightsRun}th night asked ({WardenAsks.Describe(pm)})");
                ShiftSystem.TallyNight(night, nsc, day + 1);
                if (nsc.nightsRun != Roster.NightsAgainAfter || WardenAsks.OfStaff(night) is not { staffReason: StaffAskReason.Nights }) SwFail(check, $"the {Roster.NightsAgainAfter}th night did not ask ({WardenAsks.Describe(pm)})");
                pm.asks.Clear();
                ShiftSystem.TallyNight(night, nsc, day + 2);
                if (nsc.nightsRun != Roster.NightsAgainAfter + 1 || WardenAsks.OfStaff(night) != null) SwFail(check, $"the {nsc.nightsRun}th night asked again ({WardenAsks.Describe(pm)})");

                // Back from an injury, the leave ending on site.
                Pawn hurt = S31Guard(map, r), attacker = Throwaway(map, r), control = S31Guard(map, r);
                CompStaff hsc = hurt.GetComp<CompStaff>();
                Pawn w = s.Warden();
                S31Wound(hurt, HediffDefOf.Cut, 12f);
                InjuryCase c = HurtOnDuty.Open(hurt, attacker, HurtOnDuty.CauseAssault);
                if (c == null || c.level < HurtOnDuty.Serious) SwFail(check, "(premise) no serious case was opened");
                if (WardenAsks.OfStaff(hurt) != null) SwFail(check, "an officer asked while their case was unanswered");
                HodAnswer(HodLetters(r).Single(), "RP_Hod_Leave", check);
                if (WardenAsks.OfStaff(hurt) != null || c.askedBack) SwFail(check, "an officer asked while the injury leave ran");
                Find.TickManager.DebugSetTicksGame(Find.TickManager.TicksGame + 3 * HodDay + 1);
                HodHourlyTick(hurt);
                if (WardenAsks.OfStaff(hurt) is not { staffReason: StaffAskReason.BackFromInjury } || c.askedBack) SwFail(check, $"an officer back on site after the leave did not ask, or the case was spent when the request was only raised ({WardenAsks.Describe(pm)}, asked back {c.askedBack})");
                // A word answers it, and that spends the case: not asked a second time at the return, the arrival or the hour.
                if (SwSay(w, hurt, StaffWord.Praise) == null || WardenAsks.OfStaff(hurt) != null || !c.askedBack) SwFail(check, $"a word did not answer the injury request and spend the case ({WardenAsks.Describe(pm)}, asked back {c.askedBack})");
                HodHourlyTick(hurt);
                HurtOnDuty.Notify_Returned(hurt, hsc);
                HurtOnDuty.ReadyForBackAsk(hurt, hsc);
                SwHourly(map, pm);
                if (WardenAsks.OfStaff(hurt) != null) SwFail(check, "an officer asked a second time about one case");
                // An ordinary arrival of an officer with no case: nothing.
                HurtOnDuty.Notify_Returned(control, control.GetComp<CompStaff>());
                StaffWords.Notify_Arrived(control, control.GetComp<CompStaff>());
                if (WardenAsks.OfStaff(control) != null) SwFail(check, "an ordinary arrival asked to see the warden");
                // Back on the next shift: the answer sends them back and they ask at once (on site, off the leave).
                Find.TickManager.DebugSetTicksGame(clock0);
                Pawn sent = S31Guard(map, r);
                CompStaff ssc = sent.GetComp<CompStaff>();
                S31Wound(sent, HediffDefOf.Cut, 12f);
                InjuryCase sc2 = HurtOnDuty.Open(sent, attacker, HurtOnDuty.CauseAssault);
                if (WardenAsks.OfStaff(sent) != null) SwFail(check, "(sent back) an officer asked before the answer");
                HodAnswer(HodLetters(r).Single(d => d.pawns.Contains(sent)), "RP_Hod_Back", check);
                if (sc2 == null || sc2.answer != HurtOnDuty.AnswerBack || WardenAsks.OfStaff(sent) is not { staffReason: StaffAskReason.BackFromInjury })
                    SwFail(check, $"an officer sent back on the next shift did not ask at the answer ({WardenAsks.Describe(pm)})");
                if (ssc.role == null) SwFail(check, "(premise) the officer sent back is gone");
                // (Cleared as the answer would have: the case spent. The hour raises again the request of an officer on site whose case is not, which is what it is for, and would put this one back in the queue the next part counts.)
                HurtOnDuty.Notify_BackAskClosed(ssc);
                pm.asks.Clear();

                // At home: no request, and one when they come in; home again, and it goes.
                Pawn home = ThrowawayStaff(map, r, RPSecurityDefOf.RP_Guard, atHome: true);
                CompStaff homesc = home.GetComp<CompStaff>();
                homesc.burnoutIgnoredTick = Find.TickManager.TicksGame;
                // (An answered case of theirs that no request has been made for: the hour raises it for an officer on site, and not for one at home.)
                homesc.injuries.Add(new InjuryCase { tick = Find.TickManager.TicksGame, level = HurtOnDuty.Serious, answer = HurtOnDuty.AnswerBack });
                StaffWords.Notify_BurnoutWindow(home, homesc);
                HurtOnDuty.ReadyForBackAsk(home, homesc);
                SwHourly(map, pm);
                if (WardenAsks.Of(pm, home.thingIDNumber) != null || WardenAsks.RaiseStaff(home, StaffAskReason.Nights) || WardenAsks.RaiseStaff(home, StaffAskReason.BackFromInjury)) SwFail(check, $"an officer at home ({home.thingIDNumber}) has a request ({WardenAsks.Describe(pm)})");
                StaffCommute.Arrive(home, homesc, map, g);
                if (!home.Spawned) SwFail(check, "no way in was found for the officer at home: the arrival's request was not checked");
                else
                {
                    if (WardenAsks.OfStaff(home) is not { staffReason: StaffAskReason.Burnout }) SwFail(check, $"an officer with a burnout window did not ask when they came in ({WardenAsks.Describe(pm)})");
                    StaffCommute.Leave(home);
                    WardenAsks.Hourly(map, pm);
                    if (WardenAsks.Of(pm, home.thingIDNumber) != null || WardenAsks.Live(map).Any(x => x.inmate == home)) SwFail(check, "the request of an officer gone home stayed");
                }
            });
        }

        // ---- the asks' lifecycle ------------------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// One request for each officer by rank (burnout over back-from-injury over passed-over over nights: a lesser one does not replace a greater, the same one starts its day again), a fired officer's request
        /// closes at the hour and is not live, a request lapses after a day (not the burnout's). A word answers a request: a word a day is allowed once for an officer who asked since, the memory for being heard follows a
        /// praise or a talk and not a reprimand, a word to an officer with no request gives none; the burnout request is answered only by "what's wrong?". Fails without the staff branch of the queue's hour, the rank
        /// order, the day's exception or the burnout rule.
        /// </summary>
        private static void CheckSwAskLifecycle(Map map)
        {
            const string check = "asks";
            Guarded("staff word: the asks' lifecycle", map, r =>
            {
                var s = new WardenScene(map, r);
                PrisonMap pm = AskIsolate(map);
                Pawn w = s.Warden();
                Pawn a = S31Guard(map, r), b = S31Guard(map, r);
                int now = s.Now;
                // Rank.
                if (!WardenAsks.RaiseStaff(a, StaffAskReason.Nights) || !WardenAsks.RaiseStaff(a, StaffAskReason.Nights)) SwFail(check, "the first request, or the same one again (which starts its day again), was refused");
                if (!WardenAsks.RaiseStaff(a, StaffAskReason.PassedOver) || WardenAsks.OfStaff(a).staffReason != StaffAskReason.PassedOver) SwFail(check, "a more serious request did not take the place of a lesser one");
                if (WardenAsks.RaiseStaff(a, StaffAskReason.Nights) || WardenAsks.OfStaff(a).staffReason != StaffAskReason.PassedOver) SwFail(check, "a lesser request took the place of a more serious one");
                if (pm.asks.Count(x => x.inmateId == a.thingIDNumber) != 1) SwFail(check, "two requests for one officer");
                // The clock: a request lapses after a day, the burnout's does not.
                WardenAsks.RaiseStaff(b, StaffAskReason.Burnout);
                b.GetComp<CompStaff>().burnoutIgnoredTick = now;
                int clock0 = Find.TickManager.TicksGame;
                r.Add(() => Find.TickManager.DebugSetTicksGame(clock0));
                Find.TickManager.DebugSetTicksGame(clock0 + GenDate.TicksPerDay + GenDate.TicksPerHour);
                if (WardenAsks.OfStaff(a) != null || WardenAsks.OfStaff(b) == null) SwFail(check, "a request a day old is still live, or the burnout request lapsed by the clock");
                WardenAsks.Hourly(map, pm);
                if (pm.asks.Count != 1) SwFail(check, $"the hour kept a lapsed request or dropped the burnout's ({WardenAsks.Describe(pm)})");
                Find.TickManager.DebugSetTicksGame(clock0);
                pm.asks.Clear();

                // A fired officer: the request closes at the hour, and is not live.
                Pawn fired = S31Guard(map, r);
                WardenAsks.RaiseStaff(fired, StaffAskReason.Nights);
                if (WardenAsks.Live(map).Count != 1) SwFail(check, "(premise) the request is not live");
                StaffUtility.Fire(fired, record: false);
                if (WardenAsks.Live(map).Any(x => x.inmate == fired)) SwFail(check, "a fired officer's request is still live");
                WardenAsks.Hourly(map, pm);
                if (pm.asks.Count != 0) SwFail(check, $"a fired officer's request stayed after the hour ({WardenAsks.Describe(pm)})");
                // An officer who cannot be talked to (on leave, suspended) has no request (CanAsk is CanTalkTo), and one who becomes so is moot at the hour and not listed; "Go" says so.
                Pawn resting = S31Guard(map, r), disciplined = S31Guard(map, r), turning = S31Guard(map, r);
                resting.GetComp<CompStaff>().leaveUntilTick = Find.TickManager.TicksGame + GenDate.TicksPerDay;
                disciplined.GetComp<CompStaff>().disciplineUntilTick = Find.TickManager.TicksGame + GenDate.TicksPerDay;
                if (WardenAsks.RaiseStaff(resting, StaffAskReason.Nights) || WardenAsks.RaiseStaff(disciplined, StaffAskReason.Nights) || pm.asks.Count != 0) SwFail(check, $"a request was raised for an officer on leave or suspended ({WardenAsks.Describe(pm)})");
                if (!WardenAsks.RaiseStaff(turning, StaffAskReason.Nights)) SwFail(check, "(premise) a request for an officer who can be talked to was refused");
                WardenAsk turned = WardenAsks.OfStaff(turning);
                turning.GetComp<CompStaff>().leaveUntilTick = Find.TickManager.TicksGame + GenDate.TicksPerDay;
                if (turned == null || WardenAsks.Live(map).Any(x => x.inmate == turning) || WardenAsks.GoUnready(w, turned, turning, null) != "RP_Ask_CannotTalk".Translate(turning.LabelShort).Resolve()) SwFail(check, "a request of an officer who went on leave is still listed, or \"Go\" was on for them");
                WardenAsks.Hourly(map, pm);
                if (pm.asks.Count != 0) SwFail(check, $"a request of an officer who cannot be talked to stayed after the hour ({WardenAsks.Describe(pm)})");
                pm.asks.Clear();

                // A word answers a request, once for the day.
                Pawn guard = S31Guard(map, r), none = S31Guard(map, r);
                CompStaff sc = guard.GetComp<CompStaff>();
                sc.wardenWordTick = Find.TickManager.TicksGame - 10;
                if (SwOption(w, guard, StaffWord.WhatsWrong).disabled == null) SwFail(check, "(premise) an officer spoken to a moment ago could be spoken to again with no request");
                Find.TickManager.DebugSetTicksGame(Find.TickManager.TicksGame + 1);
                WardenAsks.RaiseStaff(guard, StaffAskReason.BackFromInjury);
                if (SwOption(w, guard, StaffWord.WhatsWrong).disabled != null || SwOption(w, guard, StaffWord.Praise).disabled != null) SwFail(check, "an officer who asked since the day's word could not be spoken to again");
                int answered0 = WardenAsks.Answered;
                if (SwSay(w, guard, StaffWord.Praise) == null || WardenAsks.OfStaff(guard) != null || WardenAsks.Answered != answered0 + 1 || Memories(guard, RPStaffWordDefOf.RP_HeardByWarden) != 1)
                    SwFail(check, $"a praise did not answer the request (request {WardenAsks.OfStaff(guard) != null}, answered {WardenAsks.Answered - answered0}, heard memory {Memories(guard, RPStaffWordDefOf.RP_HeardByWarden)})");
                // No request, no memory of being heard.
                if (SwSay(w, none, StaffWord.Praise) == null || Memories(none, RPStaffWordDefOf.RP_HeardByWarden) != 0) SwFail(check, "a word to an officer who had not asked gave the memory of being heard");
                // A reprimand answers it with no good memory.
                Pawn scolded = S31Guard(map, r);
                SwUphold(map, scolded);
                WardenAsks.RaiseStaff(scolded, StaffAskReason.PassedOver);
                if (SwSay(w, scolded, StaffWord.Reprimand) == null || WardenAsks.OfStaff(scolded) != null || Memories(scolded, RPStaffWordDefOf.RP_HeardByWarden) != 0)
                    SwFail(check, $"a reprimand did not close the request, or gave the memory of being heard ({Memories(scolded, RPStaffWordDefOf.RP_HeardByWarden)})");
                // The burnout request is answered only by the talk (a praise would be refused in the window, so the answer's own rule is read directly).
                Pawn sunk = S31Guard(map, r);
                sunk.GetComp<CompStaff>().burnoutIgnoredTick = Find.TickManager.TicksGame;
                WardenAsks.RaiseStaff(sunk, StaffAskReason.Burnout);
                WardenAsk burnoutAsk = WardenAsks.OfStaff(sunk);
                if (WardenAsks.AnswerStaff(w, sunk, StaffWord.Praise, burnoutAsk, "x", true) || WardenAsks.OfStaff(sunk) == null) SwFail(check, "a praise answered a burnout request");
                if (!WardenAsks.AnswerStaff(w, sunk, StaffWord.WhatsWrong, burnoutAsk, "x", true) || WardenAsks.OfStaff(sunk) != null) SwFail(check, "\"what's wrong?\" did not answer a burnout request");
            });
        }

        // ---- what's wrong -------------------------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// "What's wrong?" names the three worst mood causes (not the fourth) and the morale band, in words the warden reads. Fails without the sort by offset or the cut at three.
        /// </summary>
        private static void CheckSwWhatsWrong(Map map)
        {
            const string check = "what's wrong";
            Guarded("staff word: what's wrong", map, r =>
            {
                var s = new WardenScene(map, r);
                AskIsolate(map);
                Pawn w = s.Warden();
                Pawn guard = S31Guard(map, r);
                MemoryThoughtHandler memories = guard.needs.mood.thoughts.memories;
                foreach (ThoughtDef def in new[] { RPHurtDefOf.RP_RushedBack, RPHurtDefOf.RP_FiredWhileHurt, RPHurtDefOf.RP_ColleagueRushedBack, RPStaffLifeDefOf.RP_LeftToSink }) memories.TryGainMemory(def);
                List<string> causes = StaffWords.WorstCauses(guard, 3);
                string worst = RPHurtDefOf.RP_RushedBack.stages[0].label.CapitalizeFirst();
                if (causes.Count != 3 || causes[0] != worst) SwFail(check, $"the worst causes are {string.Join(" / ", causes)} (three, \"{worst}\" first, expected)");
                string line = SwSay(w, guard, StaffWord.WhatsWrong);
                string band = StaffWords.BandLabel(StaffMorale.Band(guard));
                if (line == null || causes.Any(c => !line.Contains(c)) || !line.Contains(band)) SwFail(check, $"the line \"{line}\" does not name the causes {string.Join(" / ", causes)} and the band \"{band}\"");
                // (Not in the window: no roll, and the window's words are not in the line.)
                if (line != null && (line.Contains("RP_StaffWord_WrongWon".Translate(guard.LabelShort).Resolve()) || line.Contains("RP_StaffWord_WrongFailed".Translate(guard.LabelShort).Resolve()))) SwFail(check, "a word to an officer with no burnout rolled a talk");
                if (guard.GetComp<CompStaff>().burnoutTalkedTick != -1) SwFail(check, "a word to an officer with no burnout spent a burnout roll");
            });
        }

        // ---- who can be spoken to ----------------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// The word's targets: an officer on site is one, the warden is not, the state's chief is not, one on leave, one at home (not on the map) and a prisoner are not; the inmates' own test does not take an officer.
        /// The reprimand is not on the menu of an officer who has none to answer for and its options look the same for everyone else. Fails without the protected test.
        /// </summary>
        private static void CheckSwWhoCanBeSpokenTo(Map map)
        {
            const string check = "targets";
            Guarded("staff word: who can be spoken to", map, r =>
            {
                var s = new WardenScene(map, r);
                AskIsolate(map);
                Pawn w = s.Warden(), other = s.Warden();
                Pawn guard = S31Guard(map, r), chief = S31Guard(map, r), leaving = S31Guard(map, r), inmate = s.Inmate();
                if (!StaffWords.CanTalkTo(guard)) SwFail(check, "an officer on site cannot be spoken to");
                if (StaffWords.CanTalkTo(w) || StaffWords.CanTalkTo(other)) SwFail(check, "a warden can be spoken to as staff");
                chief.GetComp<CompStaff>().statePosted = true;
                if (StaffWords.CanTalkTo(chief)) SwFail(check, "the state's chief can be spoken to");
                leaving.GetComp<CompStaff>().leaveUntilTick = s.Now + GenDate.TicksPerDay;
                if (StaffWords.CanTalkTo(leaving)) SwFail(check, "an officer on leave can be spoken to");
                if (StaffWords.CanTalkTo(inmate) || !WardenGizmos.CanTalkTo(inmate) || WardenGizmos.CanTalkTo(guard)) SwFail(check, "an inmate is a staff target, or the inmates' own test takes an officer, or does not take an inmate");
                Pawn home = ThrowawayStaff(map, r, RPSecurityDefOf.RP_Guard, atHome: true);
                if (StaffWords.CanTalkTo(home)) SwFail(check, "an officer at home can be spoken to");
                // Praise and "what's wrong?" for everyone, the reprimand for none who has not one to answer for: the menus of two clean officers are the same.
                Pawn twin = S31Guard(map, r);
                string Menu(Pawn p) => string.Join("|", StaffWords.Options(w, p).Select(o => $"{o.kind}:{o.label}:{o.disabled}"));
                if (Menu(guard) != Menu(twin) || StaffWords.Options(w, guard).Count != 2) SwFail(check, $"the menus of two clean officers differ or are not two words: \"{Menu(guard)}\" / \"{Menu(twin)}\"");
            });
        }

        // ---- the paired job, on real ticks ---------------------------------------------------------------------------------------------------------------

        private static bool staffWordTickedStarted, staffWordTickedRan, staffWordTalkDone, staffWordTalkTicks;

        /// <summary>
        /// A patrolling guard stands for the talk (the paired job, seen at some tick), the word lands (the memory, the ticks, the cooldown) and the guard is let go; a second talk cut off by a forced job on the officer
        /// says nothing and spends nothing (no memory, no ticks, no cooldown), and so does one ended by an alarm that the officer would be sent to (the hostility response off: only the talk's own alarm test ends it, the
        /// word would land otherwise) and one whose officer goes on leave. Real ticks, once, after the last day's checks (see <see cref="CheckStaffWordTickedOnce"/>). Fails without the paired job, the talk's
        /// failure when the officer's half ends, or the hold: the word would land with the officer walking away, or be said to nobody.
        /// </summary>
        private static void CheckStaffWordTickedOnce(Map map)
        {
            if (staffWordTickedStarted || !lastDayTickedRan) return;
            staffWordTickedStarted = true;
            int ticks0 = Find.TickManager.TicksGame;
            staffWordTalkTicks = false;
            CheckStaffWordTalk(map);
            // (Set after the suite, and only if it went to its end: one that returned early or threw judged none of the rest, and the run says so.)
            staffWordTickedRan = staffWordTalkDone;
            int took = Find.TickManager.TicksGame - ticks0;
            RPLog.Message($"[RimPrison:test] the staff word's talk on real ticks took {took} ticks");
            // (A check that ran real ticks and left the clock where it was set it back: the game's day change has run in the days between, and runs again as the clock goes forward over them - see SwTickedGuard.)
            if (staffWordTalkTicks && took <= 0) SwFail("the talk", $"the clock was {took} ticks on after a check of real ticks (a rollback or a helper moved it back: the midnight settlement runs twice)");
        }

        private static void CheckStaffWordTalk(Map map)
        {
            const string check = "the talk";
            Guarded("staff word: the talk on real ticks", map, r =>
            {
                var s = new WardenScene(map, r);
                AskIsolate(map);
                Pawn w = s.Warden();
                CompStaff wsc = w.GetComp<CompStaff>();
                wsc.wordReadyTick = -1;
                IntVec3 spot = IntakeSystem.IntakeCell(map, IntakeSystem.IntakeSpot(map));
                IntVec3 beside = IntVec3.Invalid;
                foreach (IntVec3 d in GenAdj.AdjacentCells)
                    if ((spot + d).InBounds(map) && (spot + d).Standable(map) && (spot + d).GetFirstPawn(map) == null)
                    {
                        beside = spot + d;
                        break;
                    }
                if (!beside.IsValid)
                {
                    SwFail(check, "no free cell beside the intake: the talk on real ticks was not made (the premise of the whole suite)");
                    return;
                }
                Pawn patrol = SwTickedGuard(map, r);
                CompStaff psc = patrol.GetComp<CompStaff>();
                s.Place(w, spot);
                s.Place(patrol, beside);
                // A guard on patrol, a few cells off (the patrol is a casual job: the order must hold them).
                IntVec3 far = beside + new IntVec3(6, 0, 0);
                if (far.InBounds(map) && far.Standable(map) && patrol.CanReach(far, PathEndMode.OnCell, Danger.Deadly))
                    patrol.jobs.StartJob(JobMaker.MakeJob(RPSecurityDefOf.RP_Patrol, far), JobCondition.InterruptForced);
                else RPLog.Message("[RimPrison:test] staff word: the talk - the guard could not be put on patrol, the hold is checked on the idle guard");
                if (!WardenOrders.WordWithStaff(w, patrol, StaffWord.Praise))
                {
                    SwFail(check, "the warden could not be ordered to have a word with the guard");
                    return;
                }
                bool sawHear = false;
                IntVec3 heldAt = IntVec3.Invalid;
                staffWordTalkTicks = true;
                int ticks = s.Run(() =>
                {
                    if (patrol.CurJobDef == RPStaffWordDefOf.RP_HearTheWarden)
                    {
                        sawHear = true;
                        if (!heldAt.IsValid) heldAt = patrol.Position;
                    }
                    return psc.praiseTick >= 0;
                }, 1500);
                if (!sawHear) SwFail(check, $"the guard was never given the paired job in {ticks} ticks (job {patrol.CurJobDef?.defName})");
                if (psc.praiseTick < 0 || Memories(patrol, RPStaffWordDefOf.RP_PraisedByWarden) != 1 || wsc.wordReadyTick < 0)
                    SwFail(check, $"the word did not land in {ticks} ticks (praise tick {psc.praiseTick}, memory {Memories(patrol, RPStaffWordDefOf.RP_PraisedByWarden)}, cooldown {wsc.wordReadyTick}, warden job {w.CurJobDef?.defName})");
                else if (ticks < JobDriver_WardenWord.TalkTicks) SwFail(check, $"the word landed after {ticks} ticks, before the talk's own {JobDriver_WardenWord.TalkTicks}");
                if (heldAt.IsValid && !patrol.Position.InHorDistOf(heldAt, JobDriver_WardenWord.StayWithin + 2f)) SwFail(check, "the guard walked away during the talk");
                s.Run(() => patrol.CurJobDef != RPStaffWordDefOf.RP_HearTheWarden, 30);
                if (patrol.CurJobDef == RPStaffWordDefOf.RP_HearTheWarden || w.CurJobDef == RPStaffWordDefOf.RP_WardenWordStaff) SwFail(check, "the talk's jobs did not end with the word");

                // Cut off: a forced job on the officer (as the emergencies do) during the talk. Nothing is said, nothing is spent.
                Pawn cut = SwTickedGuard(map, r);
                CompStaff csc = cut.GetComp<CompStaff>();
                wsc.wordReadyTick = -1;
                s.Place(w, spot);
                s.Place(cut, beside);
                if (!WardenOrders.WordWithStaff(w, cut, StaffWord.Praise))
                {
                    SwFail(check, "the warden could not be ordered to have the second word");
                    return;
                }
                int held = s.Run(() => cut.CurJobDef == RPStaffWordDefOf.RP_HearTheWarden, 120);
                if (cut.CurJobDef != RPStaffWordDefOf.RP_HearTheWarden)
                {
                    SwFail(check, $"the second guard was not held in {held} ticks (job {cut.CurJobDef?.defName}, warden {w.CurJobDef?.defName})");
                    return;
                }
                Job calledAway = JobMaker.MakeJob(JobDefOf.Wait);
                calledAway.expiryInterval = 600;
                cut.jobs.StartJob(calledAway, JobCondition.InterruptForced);
                s.Run(() => w.CurJobDef != RPStaffWordDefOf.RP_WardenWordStaff, 40);
                s.Run(() => false, JobDriver_WardenWord.TalkTicks + 60);
                if (w.CurJobDef == RPStaffWordDefOf.RP_WardenWordStaff) SwFail(check, "the warden went on with the talk after the officer was called away");
                if (csc.praiseTick != -1 || csc.wardenWordTick != -1 || Memories(cut, RPStaffWordDefOf.RP_PraisedByWarden) != 0 || wsc.wordReadyTick != -1)
                    SwFail(check, $"a talk cut off said or spent something (praise {csc.praiseTick}, word {csc.wardenWordTick}, memory {Memories(cut, RPStaffWordDefOf.RP_PraisedByWarden)}, cooldown {wsc.wordReadyTick})");
                if (cut.CurJobDef == RPStaffWordDefOf.RP_HearTheWarden) SwFail(check, "the officer is still held after the talk was cut off");

                // An alarm during the talk (an inmate running amok that the guard would be sent to; the hostility response is off, so that only the talk's own alarm test can end it, as the staff break's check does):
                // both jobs end within a couple of alarm checks, and nothing is said or spent - the word would have landed within the talk's length.
                Pawn alarmed = SwTickedGuard(map, r);
                CompStaff asc = alarmed.GetComp<CompStaff>();
                if (alarmed.playerSettings == null) SwFail(check, "the talk and an alarm was not made: the guard has no player settings to set the hostility response on");
                else
                {
                    HostilityResponseMode response0 = alarmed.playerSettings.hostilityResponse;
                    alarmed.playerSettings.hostilityResponse = HostilityResponseMode.Ignore;
                    r.Add(() => alarmed.playerSettings.hostilityResponse = response0);
                    wsc.wordReadyTick = -1;
                    s.Place(w, spot);
                    s.Place(alarmed, beside);
                    if (!WardenOrders.WordWithStaff(w, alarmed, StaffWord.Praise)) SwFail(check, "the warden could not be ordered to have the word with the guard an alarm is to call away");
                    else
                    {
                        int heldFor = s.Run(() => alarmed.CurJobDef == RPStaffWordDefOf.RP_HearTheWarden, 120);
                        if (alarmed.CurJobDef != RPStaffWordDefOf.RP_HearTheWarden) SwFail(check, $"the guard was not held in {heldFor} ticks (job {alarmed.CurJobDef?.defName})");
                        else if (SwRowdyFor(map, r, s, alarmed, "the talk and an alarm") is { } rowdy)
                        {
                            int ended = s.Run(() => alarmed.CurJobDef != RPStaffWordDefOf.RP_HearTheWarden && w.CurJobDef != RPStaffWordDefOf.RP_WardenWordStaff, 2 * StaffWords.AlarmCheckTicks + 30);
                            if (alarmed.Downed || alarmed.InMentalState) SwFail(check, "the talk and an alarm was not judged: the guard was downed or in a mental state before the alarm ended the talk");
                            else if (alarmed.CurJobDef == RPStaffWordDefOf.RP_HearTheWarden || w.CurJobDef == RPStaffWordDefOf.RP_WardenWordStaff)
                                SwFail(check, $"an alarm did not end the talk within {ended} ticks (officer's job {alarmed.CurJobDef?.defName}, warden's {w.CurJobDef?.defName})");
                            s.Run(() => false, JobDriver_WardenWord.TalkTicks + 60);
                            if (asc.praiseTick != -1 || asc.wardenWordTick != -1 || Memories(alarmed, RPStaffWordDefOf.RP_PraisedByWarden) != 0 || wsc.wordReadyTick != -1)
                                SwFail(check, $"a talk ended by an alarm said or spent something (praise {asc.praiseTick}, word {asc.wardenWordTick}, memory {Memories(alarmed, RPStaffWordDefOf.RP_PraisedByWarden)}, cooldown {wsc.wordReadyTick})");
                            rowdy.mindState.mentalStateHandler.Reset();
                        }
                    }
                }

                // The officer cannot be talked to any more during the talk (put on leave): both jobs end, nothing is said or spent.
                Pawn leaving = SwTickedGuard(map, r);
                CompStaff lsc = leaving.GetComp<CompStaff>();
                wsc.wordReadyTick = -1;
                s.Place(w, spot);
                s.Place(leaving, beside);
                if (!WardenOrders.WordWithStaff(w, leaving, StaffWord.Praise)) SwFail(check, "the warden could not be ordered to have the word with the guard who is to go on leave");
                else
                {
                    s.Run(() => leaving.CurJobDef == RPStaffWordDefOf.RP_HearTheWarden, 120);
                    if (leaving.CurJobDef != RPStaffWordDefOf.RP_HearTheWarden) SwFail(check, $"the guard who is to go on leave was not held (job {leaving.CurJobDef?.defName})");
                    else
                    {
                        lsc.leaveUntilTick = s.Now + GenDate.TicksPerDay;
                        s.Run(() => leaving.CurJobDef != RPStaffWordDefOf.RP_HearTheWarden && w.CurJobDef != RPStaffWordDefOf.RP_WardenWordStaff, 40);
                        if (leaving.CurJobDef == RPStaffWordDefOf.RP_HearTheWarden || w.CurJobDef == RPStaffWordDefOf.RP_WardenWordStaff) SwFail(check, "the talk went on after the officer could not be talked to any more");
                        s.Run(() => false, JobDriver_WardenWord.TalkTicks + 60);
                        if (lsc.praiseTick != -1 || lsc.wardenWordTick != -1 || wsc.wordReadyTick != -1) SwFail(check, "a word to an officer who went on leave was said or spent");
                    }
                }
                staffWordTalkDone = true;
            });
        }

        // ---- admission and completion --------------------------------------------------------------------------------------------------------------------

        /// <summary>The map's inmate made to run amok next to an officer, reserved by them (so that no other guard is sent to it): the alarm is the officer's own. Null (and a line) when the premise is not made.</summary>
        private static Pawn SwRowdyFor(Map map, Rollback r, WardenScene s, Pawn officer, string what)
        {
            if (officer.WorkTagIsDisabled(WorkTags.Violent) || GuardUtility.AlarmFor(officer) || map.mapPawns.PrisonersOfColonySpawned.Any(x => x.InMentalState))
            {
                SwFail(what, "no alarm was made, so none was judged: the officer cannot fight, or an alarm is already on in the prison");
                return null;
            }
            Pawn rowdy = Throwaway(map, r);
            r.Add(() => rowdy.mindState.mentalStateHandler.Reset());
            postRowdies.Add(rowdy);
            r.Add(() => postRowdies.Remove(rowdy));
            IntVec3 cell = CellFinder.RandomClosewalkCellNear(officer.Position, map, 4, c => c != officer.Position && c.GetFirstPawn(map) == null);
            s.Place(rowdy, cell);
            if (officer.CurJob != null) officer.Reserve(rowdy, officer.CurJob, 1, -1, null, false);
            rowdy.mindState.mentalStateHandler.TryStartMentalState(MentalStateDefOf.Berserk, forced: true, transitionSilently: true);
            if (!GuardUtility.AlarmFor(officer))
            {
                SwFail(what, "no alarm was made, so none was judged: the inmate running amok sounded none for the officer");
                rowdy.mindState.mentalStateHandler.Reset();
                return null;
            }
            return rowdy;
        }

        /// <summary>
        /// The word is looked at again when it is ordered and when it is said: the warden's readiness (the cooldown the last word started, a warden in a mental state), the officer's alarm (one they would be sent to) and
        /// the warden's own job (the talk is the warden's job: asked of the warden who is at it, it is not "busy"). Each refused with nothing said, spent or ordered. Fails without the warden's test at the order or at the
        /// completion, without the alarm test at either, or without the own-job exception (the word the job says would never be said).
        /// </summary>
        private static void CheckSwAdmission(Map map)
        {
            const string check = "admission";
            Guarded("staff word: admission and completion", map, r =>
            {
                var s = new WardenScene(map, r);
                AskIsolate(map);
                Pawn w = s.Warden();
                CompStaff wsc = w.GetComp<CompStaff>();
                Pawn guard = S31Guard(map, r);
                CompStaff sc = guard.GetComp<CompStaff>();
                int now = s.Now;
                bool Spent() => sc.praiseTick != -1 || sc.wardenWordTick != -1 || Memories(guard, RPStaffWordDefOf.RP_PraisedByWarden) != 0;
                wsc.wordReadyTick = -1;
                if (!StaffWords.WardenCanSay(w, wsc)) SwFail(check, "(premise) a ready warden could not say a word");
                // The cooldown (shared with the inmates' word): refused at the order and at the completion, the cooldown as it was.
                wsc.wordReadyTick = now + 2 * GenDate.TicksPerHour;
                if (WardenOrders.WordWithStaff(w, guard, StaffWord.Praise) || w.CurJobDef == RPStaffWordDefOf.RP_WardenWordStaff) SwFail(check, "the word was ordered while the cooldown runs");
                if (StaffWords.Say(w, guard, StaffWord.Praise) != null || Spent() || wsc.wordReadyTick != now + 2 * GenDate.TicksPerHour) SwFail(check, $"the word was said while the cooldown runs (cooldown {wsc.wordReadyTick - now}, spent {Spent()})");
                // The warden in a mental state: neither.
                wsc.wordReadyTick = -1;
                w.mindState.mentalStateHandler.TryStartMentalState(MentalStateDefOf.Wander_Sad, forced: true, transitionSilently: true);
                r.Add(() => w.mindState.mentalStateHandler.Reset());
                if (w.InMentalState)
                {
                    if (WardenOrders.WordWithStaff(w, guard, StaffWord.Praise) || StaffWords.Say(w, guard, StaffWord.Praise) != null || Spent() || wsc.wordReadyTick != -1) SwFail(check, "a warden in a mental state ordered or said the word");
                    w.mindState.mentalStateHandler.Reset();
                }
                else SwFail(check, "(premise) no mental state could be started on the warden, so the warden in a mental state was not judged");
                // An alarm the officer would be sent to: neither, and nothing spent.
                if (SwRowdyFor(map, r, s, guard, "admission") is { } rowdy)
                {
                    if (WardenOrders.WordWithStaff(w, guard, StaffWord.Praise) || w.CurJobDef == RPStaffWordDefOf.RP_WardenWordStaff) SwFail(check, "the word was ordered to an officer an alarm calls away");
                    if (StaffWords.Say(w, guard, StaffWord.Praise) != null || Spent() || wsc.wordReadyTick != -1) SwFail(check, "the word was said to an officer an alarm calls away");
                    rowdy.mindState.mentalStateHandler.Reset();
                }
                // At it: the warden whose own job is the talk can say it (the check is of the order's staleness, not of the job being "busy").
                w.jobs.StartJob(JobMaker.MakeJob(RPStaffWordDefOf.RP_WardenWordStaff, guard), JobCondition.InterruptForced);
                if (w.CurJobDef == RPStaffWordDefOf.RP_WardenWordStaff)
                {
                    if (SwSay(w, guard, StaffWord.Praise) == null || sc.praiseTick < 0) SwFail(check, "the warden whose own job is the talk was refused the word (the own job counted as busy)");
                    w.jobs.StopAll();
                }
                else SwFail(check, $"(premise) the warden's talk job did not start ({w.CurJobDef?.defName ?? "none"}), so the warden at the talk was not judged");
            });
        }

        // ---- back from an injury, by state ------------------------------------------------------------------------------------------------------------------

        /// <summary>The injury case as a game saves and loads it (Scribe), through a file of its own, with the keys in <paramref name="strip"/> taken out of the file before it is read (an old save has none).</summary>
        private static InjuryCase SwCaseRoundTrip(InjuryCase c, params string[] strip)
        {
            string path = System.IO.Path.Combine(GenFilePaths.SaveDataFolderPath, "rp_staffword_case_roundtrip.xml");
            InjuryCase loaded = null;
            try
            {
                SafeSaver.Save(path, "staffwordtest", () => Scribe_Deep.Look(ref c, "case"));
                if (strip.Length > 0)
                {
                    System.Xml.Linq.XDocument doc = System.Xml.Linq.XDocument.Load(path);
                    foreach (string key in strip) System.Xml.Linq.Extensions.Remove(doc.Descendants(key));
                    doc.Save(path);
                }
                Scribe.loader.InitLoading(path);
                try
                {
                    Scribe_Deep.Look(ref loaded, "case");
                    Scribe.loader.FinalizeLoading();
                }
                catch
                {
                    Scribe.ForceStop();
                    throw;
                }
            }
            finally
            {
                if (System.IO.File.Exists(path)) System.IO.File.Delete(path);
            }
            return loaded;
        }

        /// <summary>
        /// The injury request stands on the state of the case, not on its age or on the moment: a first return after a long leave asks (no fortnight's limit); a case saved before the flag was kept loads as spent (the
        /// key stripped from a real save file) and an ordinary arrival asks nothing for it, while a case saved unspent loads unspent; a request outranked by the burnout's is not spent and is raised again when the
        /// burnout ends; the hour's pass puts the burnout's request in place of a lesser one; a request that lapsed spends the case and is not raised again; an officer who cannot be talked to when they come back asks
        /// when they can be (the case is not spent by a request that was not raised). Fails without the state-based flag, the legacy default, the removal of the age limit, the hour's raise or the spend at the lapse.
        /// </summary>
        private static void CheckSwBackAsk(Map map)
        {
            const string check = "back by state";
            Guarded("staff word: back from an injury by state", map, r =>
            {
                var s = new WardenScene(map, r);
                HodBegin(r);
                PrisonMap pm = AskIsolate(map);
                PrisonGame g = PrisonGame.Instance;
                Pawn w = s.Warden();
                Pawn longLeave = S31Guard(map, r), legacy = S31Guard(map, r), outranked = S31Guard(map, r), lesser = S31Guard(map, r), busy = S31Guard(map, r), lapsing = S31Guard(map, r);
                int now = s.Now;
                InjuryCase Answered(Pawn p, int daysAgo, bool spent)
                {
                    var c = new InjuryCase { id = g.story.nextInjuryCaseId++, tick = now - daysAgo * HodDay, level = HurtOnDuty.Serious, answer = HurtOnDuty.AnswerLeave, injuryUntil = now - HodDay, askedBack = spent };
                    p.GetComp<CompStaff>().injuries.Add(c);
                    return c;
                }
                bool Asks(Pawn p, StaffAskReason reason) => WardenAsks.OfStaff(p) is { } a && a.staffReason == reason;

                // A first return after a long leave: asks, however old the case (a fortnight's limit would have lost it).
                InjuryCase old = Answered(longLeave, 40, false);
                HurtOnDuty.Notify_Returned(longLeave, longLeave.GetComp<CompStaff>());
                if (!Asks(longLeave, StaffAskReason.BackFromInjury) || old.askedBack) SwFail(check, $"an officer back after a case 40 days old did not ask, or the case was spent by the request being raised ({WardenAsks.Describe(pm)}, spent {old.askedBack})");

                // A case saved before the flag was kept: loads spent, and an ordinary arrival asks nothing. One saved unspent loads unspent.
                InjuryCase kept = SwCaseRoundTrip(new InjuryCase { id = 7, answer = HurtOnDuty.AnswerLeave, askedBack = false });
                InjuryCase unkeyed = SwCaseRoundTrip(new InjuryCase { id = 8, answer = HurtOnDuty.AnswerLeave, askedBack = false }, "askedBack");
                if (kept == null || kept.askedBack || unkeyed == null || !unkeyed.askedBack) SwFail(check, $"the flag's round trip: a case saved unspent loads spent {kept?.askedBack}, a case with no key loads unspent {unkeyed?.askedBack == false} (the key's default is spent: an old case is not asked about)");
                if (unkeyed != null)
                {
                    unkeyed.tick = now - 2 * HodDay;
                    legacy.GetComp<CompStaff>().injuries.Add(unkeyed);
                    HurtOnDuty.Notify_Returned(legacy, legacy.GetComp<CompStaff>());
                    SwHourly(map, pm);
                    if (WardenAsks.OfStaff(legacy) != null) SwFail(check, "an ordinary arrival, after a case an old save carried, asked to see the warden");
                }

                // Outranked by the burnout's request: the case is not spent, and the request comes back when the burnout is over.
                CompStaff osc = outranked.GetComp<CompStaff>();
                InjuryCase mine = Answered(outranked, 3, false);
                osc.burnoutIgnoredTick = now;
                outranked.needs.mood.CurLevel = 0.2f;
                HurtOnDuty.Notify_Returned(outranked, osc);
                StaffWords.Notify_Arrived(outranked, osc);
                if (!Asks(outranked, StaffAskReason.Burnout) || mine.askedBack) SwFail(check, $"the burnout's request did not take the injury's place, or it spent the case ({WardenAsks.Describe(pm)}, spent {mine.askedBack})");
                StaffWords.ForcedTalk = true;
                r.Add(() => StaffWords.ForcedTalk = null);
                SwSay(w, outranked, StaffWord.WhatsWrong);
                StaffWords.ForcedTalk = null;
                if (osc.burnoutIgnoredTick != -1 || WardenAsks.OfStaff(outranked) != null) SwFail(check, "(premise) the burnout was not talked away, or its request stayed");
                SwHourly(map, pm);
                if (!Asks(outranked, StaffAskReason.BackFromInjury) || mine.askedBack) SwFail(check, $"the injury's request was not raised again when the burnout was over ({WardenAsks.Describe(pm)}, spent {mine.askedBack})");

                // The hour's pass: the burnout's request takes the place of a lesser one (they may resign at the midnight in between).
                CompStaff lsc = lesser.GetComp<CompStaff>();
                WardenAsks.RaiseStaff(lesser, StaffAskReason.Nights);
                lsc.burnoutIgnoredTick = now;
                SwHourly(map, pm);
                if (!Asks(lesser, StaffAskReason.Burnout)) SwFail(check, $"the hour did not put the burnout's request in place of a lesser one ({WardenAsks.Describe(pm)})");
                pm.asks.Clear();

                // One who cannot be talked to when they come back (suspended): no request and the case not spent; when they can be, the hour raises it.
                CompStaff bsc = busy.GetComp<CompStaff>();
                InjuryCase waiting = Answered(busy, 3, false);
                bsc.disciplineUntilTick = now + HodDay;
                HurtOnDuty.Notify_Returned(busy, bsc);
                if (WardenAsks.OfStaff(busy) != null || waiting.askedBack) SwFail(check, $"an officer who cannot be talked to asked, or the case was spent by a request that was not raised ({WardenAsks.Describe(pm)}, spent {waiting.askedBack})");
                bsc.disciplineUntilTick = -1;
                SwHourly(map, pm);
                if (!Asks(busy, StaffAskReason.BackFromInjury)) SwFail(check, $"the hour did not raise the injury's request for an officer who can be talked to now ({WardenAsks.Describe(pm)})");
                pm.asks.Clear();

                // A request that lapsed spends the case: it is not raised again by the hour.
                InjuryCase lapsed = Answered(lapsing, 3, false);
                HurtOnDuty.Notify_Returned(lapsing, lapsing.GetComp<CompStaff>());
                if (!Asks(lapsing, StaffAskReason.BackFromInjury)) SwFail(check, "(premise) the request was not raised");
                int clock0 = Find.TickManager.TicksGame;
                r.Add(() => Find.TickManager.DebugSetTicksGame(clock0));
                Find.TickManager.DebugSetTicksGame(clock0 + GenDate.TicksPerDay + GenDate.TicksPerHour);
                SwHourly(map, pm);
                if (!lapsed.askedBack || WardenAsks.OfStaff(lapsing) != null) SwFail(check, $"a request that lapsed did not spend the case, or was raised again ({WardenAsks.Describe(pm)}, spent {lapsed.askedBack})");
                Find.TickManager.DebugSetTicksGame(clock0);
                pm.asks.Clear();

                // An officer resting in bed (a non-casual lie-down, as medical rest is): the word cannot hold them, so there is no request and the case is not spent; when they are up, the hour raises it.
                Pawn resting = S31Guard(map, r);
                CompStaff rsc = resting.GetComp<CompStaff>();
                InjuryCase restCase = Answered(resting, 3, false);
                resting.jobs.StartJob(JobMaker.MakeJob(JobDefOf.LayDown, resting.Position), JobCondition.InterruptForced);
                r.Add(() => resting.jobs?.StopAll());
                if (resting.jobs.curDriver is not JobDriver_LayDown) SwFail(check, $"(premise) the officer was not put to lie down (job {resting.CurJobDef?.defName ?? "none"})");
                else
                {
                    if (StaffWords.CanTalkTo(resting) || StaffWords.CanAsk(resting)) SwFail(check, "an officer lying down in bed can be talked to or asked");
                    w.GetComp<CompStaff>().wordReadyTick = -1;
                    if (WardenOrders.WordWithStaff(w, resting, StaffWord.Praise)) SwFail(check, "the word was ordered to an officer resting in bed");
                    HurtOnDuty.Notify_Returned(resting, rsc);
                    SwHourly(map, pm);
                    if (WardenAsks.OfStaff(resting) != null || pm.asks.Any(a => a.inmateId == resting.thingIDNumber) || restCase.askedBack) SwFail(check, $"an officer resting in bed asked, or the case was spent ({WardenAsks.Describe(pm)}, spent {restCase.askedBack})");
                    resting.jobs.StopAll();
                    SwHourly(map, pm);
                    if (!Asks(resting, StaffAskReason.BackFromInjury)) SwFail(check, $"the hour did not raise the injury's request when the officer was up ({WardenAsks.Describe(pm)})");
                    // A request open when they lie down: not live (not counted, not shown), a lesser kind gone at the hour, the injury's kept for the clock.
                    Pawn napper = S31Guard(map, r), restedAsk = S31Guard(map, r);
                    WardenAsks.RaiseStaff(napper, StaffAskReason.Nights);
                    InjuryCase napCase = Answered(restedAsk, 3, false);
                    HurtOnDuty.Notify_Returned(restedAsk, restedAsk.GetComp<CompStaff>());
                    if (!Asks(restedAsk, StaffAskReason.BackFromInjury)) SwFail(check, "(premise) the officer about to lie down was not asked");
                    foreach (Pawn p in new[] { napper, restedAsk }) p.jobs.StartJob(JobMaker.MakeJob(JobDefOf.LayDown, p.Position), JobCondition.InterruptForced);
                    r.Add(() => napper.jobs?.StopAll());
                    r.Add(() => restedAsk.jobs?.StopAll());
                    if (WardenAsks.Live(map).Any(x => x.inmate == napper || x.inmate == restedAsk)) SwFail(check, "the request of an officer who lay down is still live");
                    WardenAsks.Hourly(map, pm);
                    if (WardenAsks.Of(pm, napper.thingIDNumber) != null) SwFail(check, "a night shifts request stayed for an officer who lay down (moot: it is not an ask the word can answer)");
                    if (!pm.asks.Any(a => a.inmateId == restedAsk.thingIDNumber && a.staffReason == StaffAskReason.BackFromInjury) || napCase.askedBack) SwFail(check, $"the injury's request did not stay for an officer who lay down, or the case was spent ({WardenAsks.Describe(pm)})");
                    pm.asks.Clear();
                }

                // The injury's request across the shifts: asked on site, kept (out of sight) while the officer is at home, and not started afresh by the next arrival - a day from the first raise, it lapses and the case is spent.
                pm.asks.Clear();
                Pawn commuter = ThrowawayStaff(map, r, RPSecurityDefOf.RP_Guard);
                S31Clean(commuter);
                CompStaff ksc = commuter.GetComp<CompStaff>();
                InjuryCase shifts = Answered(commuter, 3, false);
                HurtOnDuty.Notify_Returned(commuter, ksc);
                if (WardenAsks.OfStaff(commuter) is not { staffReason: StaffAskReason.BackFromInjury } first)
                    SwFail(check, $"(premise) the commuting officer was not asked ({WardenAsks.Describe(pm)})");
                else
                {
                    int firstTick = first.tick;
                    int clock1 = Find.TickManager.TicksGame;
                    r.Add(() => Find.TickManager.DebugSetTicksGame(clock1));
                    StaffCommute.Leave(commuter);
                    Find.TickManager.DebugSetTicksGame(clock1 + 12 * GenDate.TicksPerHour);
                    WardenAsks.Hourly(map, pm);
                    if (!pm.asks.Any(a => a.inmateId == commuter.thingIDNumber && a.staff && a.staffReason == StaffAskReason.BackFromInjury && a.tick == firstTick) || shifts.askedBack)
                        SwFail(check, $"the injury's request did not stay in the queue while the officer was at home ({WardenAsks.Describe(pm)}, spent {shifts.askedBack})");
                    if (WardenAsks.Live(map).Any(x => x.inmate == commuter)) SwFail(check, "the request of an officer at home is live");
                    StaffCommute.Arrive(commuter, ksc, map, g);
                    if (!commuter.Spawned) SwFail(check, "no way in was found for the commuting officer: the arrival's request was not checked");
                    else if (WardenAsks.OfStaff(commuter) is not { staffReason: StaffAskReason.BackFromInjury } again || again.tick != firstTick)
                        SwFail(check, $"the arrival did not find the injury's request as it was, from {firstTick} ({WardenAsks.Describe(pm)}): its day was started again");
                    else
                    {
                        StaffCommute.Leave(commuter);
                        Find.TickManager.DebugSetTicksGame(firstTick + GenDate.TicksPerDay + GenDate.TicksPerHour);
                        WardenAsks.Hourly(map, pm);
                        if (!shifts.askedBack || pm.asks.Any(a => a.inmateId == commuter.thingIDNumber)) SwFail(check, $"the injury's request did not lapse a day after it was first raised, over two shifts, spending the case ({WardenAsks.Describe(pm)}, spent {shifts.askedBack})");
                        StaffCommute.Arrive(commuter, ksc, map, g);
                        if (commuter.Spawned && (WardenAsks.OfStaff(commuter) != null || pm.asks.Any(a => a.inmateId == commuter.thingIDNumber))) SwFail(check, "the injury's request was raised again after it lapsed");
                    }
                    Find.TickManager.DebugSetTicksGame(clock1);
                }

                // An officer let go with the injury's request kept: it goes with them (the keep is for the employed).
                pm.asks.Clear();
                Pawn leaver = S31Guard(map, r);
                Answered(leaver, 3, false);
                HurtOnDuty.Notify_Returned(leaver, leaver.GetComp<CompStaff>());
                if (!Asks(leaver, StaffAskReason.BackFromInjury)) SwFail(check, "(premise) the officer to be let go was not asked");
                StaffUtility.Fire(leaver, record: false);
                WardenAsks.Hourly(map, pm);
                if (pm.asks.Any(a => a.inmateId == leaver.thingIDNumber)) SwFail(check, $"the injury's request of a fired officer stayed ({WardenAsks.Describe(pm)})");
            });
        }

        // ---- the surfaces of a staff ask -----------------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// A staff ask on every screen that shows one: the HUD counts it and its tip names the officer and the reason, Intel's row (the words, the hours, "Go" on for a ready warden with the staff tip and off with its reason
        /// in a cooldown), and "Go" itself (the officer selected and the word's menu opened - no walk, no job). Fails without the staff branch of the row, the tip or "Go".
        /// </summary>
        private static void CheckSwAskSurfaces(Map map)
        {
            const string check = "surfaces";
            Guarded("staff word: the surfaces of a staff ask", map, r =>
            {
                var s = new WardenScene(map, r);
                PrisonMap pm = AskIsolate(map);
                Pawn w = s.Warden();
                CompStaff wsc = w.GetComp<CompStaff>();
                Pawn guard = S31Guard(map, r);
                int now = s.Now;
                wsc.wordReadyTick = -1;
                WardenAsks.RaiseStaff(guard, StaffAskReason.PassedOver);
                if (WardenAsks.OfStaff(guard) is not { } ask)
                {
                    SwFail(check, "(premise) no staff request was raised");
                    return;
                }
                string reason = WardenAsks.ReasonText(map, guard, null, ask);
                (int count, string hud) = PrisonHUD.AsksLine(map);
                if (count != 1 || !hud.Contains(guard.LabelShort) || !hud.Contains(reason)) SwFail(check, $"the HUD counts {count} (1 expected) and its tip \"{hud}\" lacks the officer or \"{reason}\"");
                // Intel's row.
                (string rowReason, int hours, string why, string tip) = WardenAsks.Row(map, w, ask, guard, null, now);
                if (rowReason != reason || hours != 24 || why != null || tip != "RP_IntelAskGoStaffTip".Translate(guard.LabelShort).Resolve()) SwFail(check, $"Intel's row reads \"{rowReason}\" / {hours} h / go off \"{why}\" / tip \"{tip}\" for a ready warden (\"{reason}\", 24 h, on, the staff tip expected)");
                wsc.wordReadyTick = now + 2 * GenDate.TicksPerHour;
                (_, _, why, tip) = WardenAsks.Row(map, w, ask, guard, null, now);
                if (why == null || tip != why) SwFail(check, "Intel's \"Go\" was on in the warden's cooldown, or its tip did not say why not");
                wsc.wordReadyTick = -1;
                // "Go": the officer selected, the word's menu open, no walk and no word ordered.
                Find.Selector.ClearSelection();
                r.Add(() =>
                {
                    Find.Selector.ClearSelection();
                    foreach (FloatMenu m in Find.WindowStack.Windows.OfType<FloatMenu>().ToList()) Find.WindowStack.TryRemove(m, doCloseSound: false);
                });
                int menus0 = Find.WindowStack.Windows.OfType<FloatMenu>().Count();
                WardenAsks.Go(w, ask, guard, null);
                FloatMenu menu = Find.WindowStack.Windows.OfType<FloatMenu>().LastOrDefault();
                var options = menu == null ? null : AccessTools.Field(typeof(FloatMenu), "options")?.GetValue(menu) as List<FloatMenuOption>;
                if (!Find.Selector.IsSelected(guard)) SwFail(check, "\"Go\" did not select the officer");
                if (Find.WindowStack.Windows.OfType<FloatMenu>().Count() != menus0 + 1 || options == null || options.Count != StaffWords.Options(w, guard).Count) SwFail(check, $"\"Go\" did not open the word's menu ({options?.Count.ToString() ?? "no menu"} options, {StaffWords.Options(w, guard).Count} expected)");
                if (w.CurJobDef == RPStaffWordDefOf.RP_WardenWordStaff || w.CurJobDef == RPWardenDefOf.RP_WardenWalk) SwFail(check, "\"Go\" sent the warden off on a walk or ordered a word before one was chosen");
            });
        }

        // ---- the saveload plan --------------------------------------------------------------------------------------------------------------------------

        private static int swSeedGuardId = -1, swSeedHomeId = -1;
        private static (int word, int praise, int talked, int mark, int rise) swSeedFields, swSeedHomeFields;

        /// <summary>
        /// A guard made for the round trip: on site with every new field off its default (a word, a praise, a burnout talk, the reprimand's count and rise, a burnout window running) and a request of the nights' reason
        /// in the map's queue (it is added to the queue the requests' seed made, whose own check compares the whole queue). Put back by <see cref="CheckStaffWordAfterReload"/>.
        /// </summary>
        private static void SeedStaffWordForReload(Map map)
        {
            PrisonMap pm = PrisonMap.Of(map);
            StaffRoleDef role = RPSecurityDefOf.RP_Guard;
            Pawn guest = StaffUtility.GenerateCandidate(role);
            GenSpawn.Spawn(guest, IntakeSystem.IntakeCell(map, IntakeSystem.IntakeSpot(map)), map);
            StaffUtility.ApplyRole(guest, role, record: false);
            NoMentalStateTraits(guest);
            NoMentalStateHediffs(guest);
            CompStaff sc = guest.GetComp<CompStaff>();
            int now = Find.TickManager.TicksGame;
            (sc.wardenWordTick, sc.praiseTick, sc.burnoutTalkedTick, sc.upheldCountAtLastReprimand, sc.lastUpheldRiseTick) = (Mathf.Max(1, now - 100), Mathf.Max(2, now - 200), Mathf.Max(3, now - 300), 2, Mathf.Max(4, now - 400));
            sc.burnoutIgnoredTick = Mathf.Max(1, now - 500);
            swSeedFields = (sc.wardenWordTick, sc.praiseTick, sc.burnoutTalkedTick, sc.upheldCountAtLastReprimand, sc.lastUpheldRiseTick);
            swSeedGuardId = guest.thingIDNumber;
            pm.asks.Add(new WardenAsk { inmateId = guest.thingIDNumber, staff = true, staffReason = StaffAskReason.Nights, tick = Mathf.Max(1, now - 1234) });
            // (The requests' own check compares the queue it seeded as it stood: this request is part of it now.)
            if (askSeed != null) askSeed = WardenAsks.Describe(pm);
            // An officer at home too, every field off its default and none the same as the first's (the fields are saved with the officer, on the map or not; a request is only for one on site, so there is none).
            Pawn away = StaffUtility.GenerateCandidate(role);
            GenSpawn.Spawn(away, IntakeSystem.IntakeCell(map, IntakeSystem.IntakeSpot(map)), map);
            StaffUtility.ApplyRole(away, role, record: false);
            NoMentalStateTraits(away);
            NoMentalStateHediffs(away);
            StaffCommute.Leave(away);
            CompStaff asc = away.GetComp<CompStaff>();
            (asc.wardenWordTick, asc.praiseTick, asc.burnoutTalkedTick, asc.upheldCountAtLastReprimand, asc.lastUpheldRiseTick) = (Mathf.Max(5, now - 1100), Mathf.Max(6, now - 1200), Mathf.Max(7, now - 1300), 3, Mathf.Max(8, now - 1400));
            swSeedHomeFields = (asc.wardenWordTick, asc.praiseTick, asc.burnoutTalkedTick, asc.upheldCountAtLastReprimand, asc.lastUpheldRiseTick);
            swSeedHomeId = away.thingIDNumber;
            RPLog.Message($"[RimPrison:test] saveload staff word: guard {guest.thingIDNumber} and the officer at home {away.thingIDNumber} {StaffWords.Describe(map)}, asks {WardenAsks.Describe(pm)}");
        }

        /// <summary>
        /// The seeded guard came back: every field as it was seeded, its request still live and about the nights, the burnout line reading from the window; then the guard is taken out. Fails if a new field is not saved
        /// or the staff flag of the request is lost.
        /// </summary>
        private static void CheckStaffWordAfterReload(Map map)
        {
            if (swSeedGuardId < 0) return;
            Pawn guest = map.mapPawns.FreeColonistsSpawned.FirstOrDefault(x => x.thingIDNumber == swSeedGuardId);
            if (guest == null) reloadProblems.Add($"the seeded guard of the staff word did not come back (id {swSeedGuardId})");
            else
            {
                CompStaff sc = guest.GetComp<CompStaff>();
                if ((sc.wardenWordTick, sc.praiseTick, sc.burnoutTalkedTick, sc.upheldCountAtLastReprimand, sc.lastUpheldRiseTick) != swSeedFields)
                    reloadProblems.Add($"the staff word's fields came back changed: {(sc.wardenWordTick, sc.praiseTick, sc.burnoutTalkedTick, sc.upheldCountAtLastReprimand, sc.lastUpheldRiseTick)} (seeded {swSeedFields})");
                if (WardenAsks.OfStaff(guest) is not { staffReason: StaffAskReason.Nights } || !WardenAsks.Live(map).Any(x => x.inmate == guest && x.ask.staff))
                    reloadProblems.Add("the seeded officer's request did not come back live, with its staff flag and reason");
                if (!StaffWords.InBurnoutWindow(sc) || StaffWords.BurnoutLine(guest, sc) == null) reloadProblems.Add("the seeded burnout window did not come back");
                PrisonGame.Instance.home.Remove(guest);
                if (!guest.Destroyed) guest.Destroy(DestroyMode.Vanish);
                StaffCareers.InvalidateLeads();
            }
            swSeedGuardId = -1;
            if (swSeedHomeId < 0) return;
            PrisonGame g = PrisonGame.Instance;
            Pawn away = g.OffSite.FirstOrDefault(x => x.thingIDNumber == swSeedHomeId);
            if (away == null) reloadProblems.Add($"the seeded officer at home of the staff word did not come back (id {swSeedHomeId})");
            else
            {
                CompStaff asc = away.GetComp<CompStaff>();
                if ((asc.wardenWordTick, asc.praiseTick, asc.burnoutTalkedTick, asc.upheldCountAtLastReprimand, asc.lastUpheldRiseTick) != swSeedHomeFields)
                    reloadProblems.Add($"the staff word's fields of the officer at home came back changed: {(asc.wardenWordTick, asc.praiseTick, asc.burnoutTalkedTick, asc.upheldCountAtLastReprimand, asc.lastUpheldRiseTick)} (seeded {swSeedHomeFields})");
                g.home.Remove(away);
                if (!away.Destroyed) away.Destroy(DestroyMode.Vanish);
                StaffCareers.InvalidateLeads();
            }
            swSeedHomeId = -1;
        }
    }
}
