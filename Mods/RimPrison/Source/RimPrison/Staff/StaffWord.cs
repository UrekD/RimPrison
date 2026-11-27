using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace RimPrison
{
    [DefOf]
    public static class RPStaffWordDefOf
    {
        public static JobDef RP_WardenWordStaff;
        public static JobDef RP_HearTheWarden;
        public static ThoughtDef RP_PraisedByWarden;
        public static ThoughtDef RP_ReprimandedByWarden;
        public static ThoughtDef RP_HeardByWarden;

        static RPStaffWordDefOf() => DefOfHelper.EnsureInitializedInCtor(typeof(RPStaffWordDefOf));
    }

    /// <summary>What the warden can say to a member of staff (see <see cref="StaffWords.Options"/>).</summary>
    public enum StaffWord : byte
    {
        /// <summary>Good work, said to their face: a lift, and a little more integrity.</summary>
        Praise,
        /// <summary>For an upheld complaint, within the week: a sting, and the complaint's weight fades a day sooner.</summary>
        Reprimand,
        /// <summary>Asking what is wrong: their three worst mood causes and their morale, and for one who was left to sink, a try at talking them round.</summary>
        WhatsWrong,
    }

    /// <summary>One thing the warden can say to an officer now: what it is, and why not (a resolved phrase) when it cannot be said.</summary>
    public struct StaffWordOption
    {
        public StaffWord kind;
        public string label, desc, disabled;
    }

    /// <summary>
    /// A word with an officer (gap analysis 8, item 5): the warden's "a word" gizmo also takes a member of staff on site (not the warden, not the state's chief), through its own job and kinds - praise
    /// (once a week), a reprimand (only after an upheld complaint, within the week), and "what's wrong?" (their worst mood causes and morale; for an officer in the burnout window, the warden's Social against
    /// the countdown, once for each burnout). The word shares the inmates' three-hour cooldown (<see cref="WardenSystem.WordCooldownHours"/>) and is one an officer a day, unless it answers their own ask (<see cref="WardenAsks"/>).
    /// The officer stands for it (<see cref="JobDriver_HearTheWarden"/>). The burnout's own shape is <see cref="StaffLives.Daily"/>'s: one who was left to sink resigns at the first midnight inside
    /// <see cref="StaffLives.BurnoutWindowDays"/> days with their mood under <see cref="StaffCareers.BurntOutBelow"/>.
    /// </summary>
    public static class StaffWords
    {
        /// <summary>Praise is for an officer once in this many days.</summary>
        public const int PraiseDays = 7;
        public const float PraiseIntegrity = 1f;
        /// <summary>The roll of "what's wrong?" against a burnout: 0.25 + Social x 0.05, at most 0.85.</summary>
        public const float TalkBase = 0.25f, TalkPerSocial = 0.05f, TalkMax = 0.85f;
        /// <summary>The ticks the officer is kept beyond the talk itself (a word said late is not lost).</summary>
        public const int HoldGraceTicks = 300;
        /// <summary>How often a talk looks for an alarm the officer would be sent to (as a staff break does).</summary>
        public const int AlarmCheckTicks = 30;

        private static int Now => Find.TickManager.TicksGame;

        /// <summary>For a check: the roll of the burnout talk (null: the dice).</summary>
        internal static bool? ForcedTalk;

        /// <summary>For a check: the hour's pass does not raise a request for an officer in a burnout window (a check that runs the hour's pass on an emptied queue would find a real officer's in it). The rollback sets it, a check that is about the pass clears it.</summary>
        internal static bool HourlyRaiseOff;

        /// <summary>Whom the word can be said to: a member of staff of the prison on site, awake, working here (not the warden, not the state's chief, not off sick or on leave, not suspended), in their right mind, not held and not resting in bed.</summary>
        public static bool CanTalkTo(Pawn p) =>
            p is { Spawned: true, Dead: false, Destroyed: false, Downed: false } && p.Faction == Faction.OfPlayer && p.RaceProps.Humanlike && !p.Drafted && !p.InMentalState && p.Awake() && !Resting(p)
            && p.GetComp<CompStaff>() is { role: not null, Protected: false, pendingFire: 0 } sc && StaffCareers.Available(sc) && !HostageCrisis.IsHeld(p);

        /// <summary>Awake in bed, for rest: lying down (a non-casual job, as <see cref="MayHold"/> turns away) or under medical rest in a bed. The talk cannot hold them, so neither the word nor a request is for them.</summary>
        public static bool Resting(Pawn p) =>
            p.jobs?.curDriver is JobDriver_LayDown || (p.InBed() && HealthAIUtility.ShouldSeekMedicalRest(p));

        /// <summary>
        /// Whom a request to see the warden can be for: whom the warden could talk to (<see cref="CanTalkTo"/>) on a map of the prison's. One on leave, suspended, downed, asleep, in a mental state or held has none open, and
        /// one whose officer becomes any of these is moot at the hour (see <see cref="WardenAsks.Hourly"/>); one at home has none. The state-based asks (the burnout's, the injury's) are raised again when they can be answered.
        /// </summary>
        public static bool CanAsk(Pawn p) => CanTalkTo(p) && p.MapHeld is { IsPlayerHome: true };

        // ---- The burnout window --------------------------------------------------------------------------------------------

        /// <summary>A burnout warning was ignored, and its days of risk have not run out: they resign at the first midnight in it that finds their mood under <see cref="StaffCareers.BurntOutBelow"/>.</summary>
        public static bool InBurnoutWindow(CompStaff sc) =>
            sc != null && sc.burnoutIgnoredTick >= 0 && Now - sc.burnoutIgnoredTick <= StaffLives.BurnoutWindowDays * GenDate.TicksPerDay;

        /// <summary>The roll against this burnout was made already (the talk is once for each burnout: a new burnout, a new <see cref="CompStaff.burnoutIgnoredTick"/>, is a new roll).</summary>
        public static bool RollSpent(CompStaff sc) => sc.burnoutIgnoredTick >= 0 && sc.burnoutTalkedTick >= sc.burnoutIgnoredTick;

        public static bool AtRisk(Pawn p) => (p.needs?.mood?.CurLevelPercentage ?? 1f) < StaffCareers.BurntOutBelow;

        /// <summary>Whole days of risk left (at least one while the window runs).</summary>
        public static int DaysLeft(CompStaff sc) =>
            Mathf.Max(1, Mathf.CeilToInt((sc.burnoutIgnoredTick + StaffLives.BurnoutWindowDays * GenDate.TicksPerDay - Now) / (float)GenDate.TicksPerDay));

        /// <summary>The record's line for an officer in the burnout window, or null: at risk tonight (the mood is under the line), else the days of risk left.</summary>
        public static string BurnoutLine(Pawn p, CompStaff sc)
        {
            if (!InBurnoutWindow(sc)) return null;
            // (Only one the midnight pass would look at is "at risk tonight": StaffLives.Daily skips one on leave, suspended or held.)
            return AtRisk(p) && StaffCareers.Available(sc) && !HostageCrisis.IsHeld(p) ? "RP_StaffBurnout_AtRisk".Translate().Resolve() : "RP_StaffBurnout_Days".Translate(DaysLeft(sc)).Resolve();
        }

        /// <summary>The Staff tab's row tooltip: the morale band (always) and the burnout line (in the window).</summary>
        public static string RowTip(Pawn p, CompStaff sc)
        {
            string tip = "RP_StaffRowMorale".Translate(BandLabel(StaffMorale.Band(p))).Resolve();
            if (BurnoutLine(p, sc) is { } burnout) tip += "\n" + burnout;
            if (WardenAsks.Of(p) is { staff: true } ask) tip += "\n" + "RP_StaffRowAsks".Translate(WardenAsks.ReasonText(p.MapHeld, p, null, ask)).Resolve();
            return tip;
        }

        public static string BandLabel(MoraleBand band) => ("RP_StaffMoraleBand_" + band).Translate().Resolve();

        // ---- What can be said ------------------------------------------------------------------------------------------------

        /// <summary>
        /// What the warden can say to this officer: praise (not for one in the burnout window: no free cure; once a week), a reprimand (only offered after an upheld complaint within the week that has not been
        /// reprimanded yet), and "what's wrong?". Each with why not when it cannot be said (they were spoken to today, unless they asked since).
        /// </summary>
        public static List<StaffWordOption> Options(Pawn warden, Pawn officer)
        {
            var options = new List<StaffWordOption>();
            CompStaff sc = officer?.GetComp<CompStaff>();
            if (sc?.role == null) return options;
            int now = Now;
            // (A never-used tick, -1, never blocks: a word on the first day of the game is allowed.)
            bool spokenToday = sc.wardenWordTick >= 0 && now - sc.wardenWordTick < GenDate.TicksPerDay && !WardenAsks.AskedSince(officer, sc.wardenWordTick);
            string today = spokenToday ? "RP_WardenWhy_SpokenToday".Translate(officer.LabelShort).Resolve() : null;
            string praiseWhy = InBurnoutWindow(sc) ? "RP_StaffWord_Why_Burnout".Translate(officer.LabelShort).Resolve()
                : sc.praiseTick >= 0 && now - sc.praiseTick < PraiseDays * GenDate.TicksPerDay ? "RP_StaffWord_Why_PraisedThisWeek".Translate(officer.LabelShort).Resolve() : today;
            options.Add(new StaffWordOption { kind = StaffWord.Praise, label = "RP_StaffWord_Praise".Translate(), desc = "RP_StaffWord_PraiseDesc".Translate(PraiseDays), disabled = praiseWhy });
            if (ComplaintSystem.ReprimandOffered(sc))
                options.Add(new StaffWordOption { kind = StaffWord.Reprimand, label = "RP_StaffWord_Reprimand".Translate(), desc = "RP_StaffWord_ReprimandDesc".Translate(), disabled = today });
            // (The burnout request is about the talk: a word said to them today - a reprimand - does not cost them their one try before the midnight.)
            bool burnoutTalkOpen = WardenAsks.OfStaff(officer) is { staffReason: StaffAskReason.Burnout } && InBurnoutWindow(sc) && !RollSpent(sc);
            options.Add(new StaffWordOption { kind = StaffWord.WhatsWrong, label = "RP_StaffWord_Wrong".Translate(), desc = "RP_StaffWord_WrongDesc".Translate(), disabled = burnoutTalkOpen ? null : today });
            return options;
        }

        /// <summary>The float menu of what can be said (the gizmo's target and Intel's "Go" both open it).</summary>
        public static void OpenMenu(Pawn warden, Pawn officer)
        {
            var menu = new List<FloatMenuOption>();
            foreach (StaffWordOption o in Options(warden, officer))
            {
                StaffWordOption opt = o;
                menu.Add(opt.disabled != null
                    ? new FloatMenuOption(opt.label + " (" + opt.disabled + ")", null)
                    : new FloatMenuOption(opt.label, () => WardenOrders.WordWithStaff(warden, officer, opt.kind)));
            }
            if (menu.Count > 0) Find.WindowStack.Add(new FloatMenu(menu));
        }

        // ---- The word, said ----------------------------------------------------------------------------------------------------

        /// <summary>The three worst things on their mind (the mood thoughts that weigh most, with a negative effect), as their labels.</summary>
        public static List<string> WorstCauses(Pawn p, int count)
        {
            var groups = new List<Thought>();
            ThoughtHandler thoughts = p.needs?.mood?.thoughts;
            thoughts?.GetDistinctMoodThoughtGroups(groups);
            var scored = new List<(float offset, string label)>();
            if (thoughts != null)
                foreach (Thought t in groups)
                    if (thoughts.MoodOffsetOfGroup(t) is var offset && offset < 0f) scored.Add((offset, t.LabelCap));
            scored.Sort((a, b) => a.offset != b.offset ? a.offset.CompareTo(b.offset) : string.CompareOrdinal(a.label, b.label));
            return scored.Take(count).Select(s => s.label).ToList();
        }

        /// <summary>
        /// The warden's Social, as the skill stands: <c>SkillRecord.Level</c> is 0 for a skill that is "totally disabled", and the warden's work types are all shut but the emergencies and self-care
        /// (<c>Patch_Pawn_GetDisabledWorkTypes_Warden</c>), which disables Social for every warden. A pawn who is incapable of Social itself counts as 0: the <c>Social</c> work tag disabled by their own
        /// story (backstories, traits, genes: <see cref="Pawn_StoryTracker.DisabledWorkTagsBackstoryTraitsAndGenes"/>; Social has no <c>disablingWorkTags</c> in the skill def). Not <c>Pawn.WorkTagIsDisabled</c>,
        /// which also reads what the warden's post, kind, hediffs and quests add: only the warden's own story says they cannot talk.
        /// </summary>
        public static int SocialLevel(Pawn warden)
        {
            SkillRecord social = warden.skills?.GetSkill(SkillDefOf.Social);
            if (social == null || IncapableOfSocial(warden)) return 0;
            return Mathf.Clamp(social.levelInt + social.Aptitude, 0, 20);
        }

        /// <summary>The pawn's own story (backstories, traits, genes) disables the Social work tag.</summary>
        public static bool IncapableOfSocial(Pawn p) => p.story != null && (p.story.DisabledWorkTagsBackstoryTraitsAndGenes & WorkTags.Social) != WorkTags.None;

        /// <summary>The chance that the warden talks a burnt-out officer round.</summary>
        public static float TalkChance(Pawn warden) => Mathf.Min(TalkMax, TalkBase + TalkPerSocial * SocialLevel(warden));

        /// <summary>The warden can say a word now: a warden (not down, not held, away or at another ability) whose word cooldown is not running. Asked of the warden who is at the staff word itself too.</summary>
        public static bool WardenCanSay(Pawn warden, CompStaff wsc) =>
            wsc != null && WardenSystem.IsWarden(warden) && WardenSystem.Unready(warden, wsc.wordReadyTick, RPStaffWordDefOf.RP_WardenWordStaff) == null;

        /// <summary>An alarm sounds that this officer would be sent to (a riot, an escape, a fight: <see cref="GuardUtility.AlarmFor"/>): a talk with them ends, and nothing is said or spent.</summary>
        public static bool CalledAway(Pawn officer) => GuardUtility.AlarmFor(officer);

        /// <summary>
        /// The word, said now: what it does is the kind's (see <see cref="Options"/>), and the officer remembers it. Returns the line the warden reads (null: it was not said). Starts the cooldown and the officer's day.
        /// The order was given some hundreds of ticks ago: it is looked at again, and a word that is not so any more is not said (nothing is spent).
        /// </summary>
        public static string Say(Pawn warden, Pawn officer, StaffWord kind)
        {
            CompStaff sc = officer.GetComp<CompStaff>(), wsc = warden.GetComp<CompStaff>();
            if (sc == null || wsc == null) return null;
            // (The order was given some hundreds of ticks ago: the officer, the warden - at it, not down, not held, the cooldown not running - and the alarm are looked at again.)
            if (!WardenCanSay(warden, wsc) || !CanTalkTo(officer) || CalledAway(officer) || !Options(warden, officer).Any(o => o.kind == kind && o.disabled == null))
            {
                Messages.Message("RP_WardenWord_Gone".Translate(warden.LabelShort, officer.LabelShort), warden, MessageTypeDefOf.RejectInput, historical: false);
                return null;
            }
            int now = Now;
            Map map = officer.MapHeld;
            // (Read before anything changes: what answers the request is the word, and the burnout talk ends the window it was asked about.)
            WardenAsk ask = WardenAsks.OfStaff(officer);
            string askText = ask == null ? null : WardenAsks.ReasonText(map, officer, null, ask);
            bool inWindow = InBurnoutWindow(sc);
            string line;
            switch (kind)
            {
                case StaffWord.Praise:
                    // (A new hire's integrity is rolled by the hour's pass: rolled here by the same roll, so that the praise is not lost on them. First: nothing else of the word's is drawn from the dice before it.)
                    if (sc.integrity < 0f) sc.integrity = CorruptionSystem.RollIntegrity(officer);
                    officer.needs?.mood?.thoughts.memories.TryGainMemory(RPStaffWordDefOf.RP_PraisedByWarden);
                    sc.integrity = Mathf.Min(100f, sc.integrity + PraiseIntegrity);
                    sc.praiseTick = now;
                    Story.Record(RPChronicleDefOf.RP_Chr_Staff, 1, "RP_Chr_StaffPraised".Translate(warden.LabelShort, officer.LabelShort), officer, warden);
                    line = "RP_StaffWord_Praised".Translate(officer.LabelShort).Resolve();
                    break;
                case StaffWord.Reprimand:
                    officer.needs?.mood?.thoughts.memories.TryGainMemory(RPStaffWordDefOf.RP_ReprimandedByWarden);
                    ComplaintSystem.Reprimanded(sc);
                    Story.Record(RPChronicleDefOf.RP_Chr_Staff, 1, "RP_Chr_StaffReprimanded".Translate(warden.LabelShort, officer.LabelShort), officer, warden);
                    line = "RP_StaffWord_Reprimanded".Translate(officer.LabelShort).Resolve();
                    break;
                default:
                    line = WhatsWrong(warden, officer, sc, inWindow);
                    break;
            }
            sc.wardenWordTick = now;
            WardenSystem.StartWordCooldown(warden);
            Messages.Message(line, officer, MessageTypeDefOf.NeutralEvent, historical: false);
            // (They had asked to see the warden: the word answers it.)
            WardenAsks.AnswerStaff(warden, officer, kind, ask, askText, inWindow);
            return line;
        }

        private static string WhatsWrong(Pawn warden, Pawn officer, CompStaff sc, bool inWindow)
        {
            List<string> causes = WorstCauses(officer, 3);
            string band = BandLabel(StaffMorale.Band(officer));
            string told = causes.Count == 0 ? "RP_StaffWord_WrongNothing".Translate(officer.LabelShort, band).Resolve()
                : "RP_StaffWord_WrongTold".Translate(officer.LabelShort, GenText.ToCommaList(causes, useAnd: true), band).Resolve();
            if (!inWindow) return told;
            // (The countdown: one try for each burnout. A try made already is not made again, and the word says so.)
            if (RollSpent(sc)) return told + " " + "RP_StaffWord_WrongSpent".Translate(officer.LabelShort).Resolve();
            bool won = ForcedTalk ?? Rand.Chance(TalkChance(warden));
            sc.burnoutTalkedTick = Now;
            if (!won) return told + " " + "RP_StaffWord_WrongFailed".Translate(officer.LabelShort).Resolve();
            // (The window ends: StaffLives.Daily has nothing to resign them over, and StaffCareers.BurntOut follows the field.)
            sc.burnoutIgnoredTick = -1;
            officer.needs?.mood?.thoughts.memories.TryGainMemory(RPStaffLifeDefOf.RP_ManagementListened);
            Story.Record(RPChronicleDefOf.RP_Chr_Staff, 1, "RP_Chr_StaffTalkedRound".Translate(warden.LabelShort, officer.LabelShort), officer, warden);
            return told + " " + "RP_StaffWord_WrongWon".Translate(officer.LabelShort).Resolve();
        }

        // ---- The officer stands for it ------------------------------------------------------------------------------------------

        /// <summary>The warden is saying a word to this officer now (their job's target): what the officer's own job reads to know the talk is still on.</summary>
        public static bool Talking(Pawn warden, Pawn officer) =>
            warden?.CurJob is { } job && job.def == RPStaffWordDefOf.RP_WardenWordStaff && job.targetA.Thing == officer;

        /// <summary>The officer's own job can be put aside for the talk: it is one the commute would cut short too (not carrying, not restraining, not mid-procedure).</summary>
        public static bool MayHold(Pawn officer)
        {
            if (officer.carryTracker?.CarriedThing != null) return false;
            JobDef cur = officer.CurJobDef;
            return cur == null || cur.casualInterruptible || cur == JobDefOf.Wait || cur == JobDefOf.Wait_Wander || cur == JobDefOf.GotoWander || cur == RPStaffWordDefOf.RP_HearTheWarden;
        }

        /// <summary>The warden has reached them: the officer is given the paired job and stands facing the warden. False (and a line) when they cannot be held: the warden's job then fails with nothing said, spent or done.</summary>
        public static bool Hold(Pawn warden, Pawn officer)
        {
            if (!CanTalkTo(officer) || CalledAway(officer) || !MayHold(officer) || officer.jobs == null)
            {
                Messages.Message("RP_StaffWord_Busy".Translate(officer.LabelShort), officer, MessageTypeDefOf.RejectInput, historical: false);
                return false;
            }
            Job job = JobMaker.MakeJob(RPStaffWordDefOf.RP_HearTheWarden, warden);
            officer.jobs.StartJob(job, JobCondition.InterruptForced);
            return officer.CurJobDef == RPStaffWordDefOf.RP_HearTheWarden;
        }

        /// <summary>The talk is over: the officer's half of it ends (if they are still at it).</summary>
        public static void Release(Pawn officer)
        {
            if (officer?.CurJobDef == RPStaffWordDefOf.RP_HearTheWarden) officer.jobs.EndCurrentJob(JobCondition.Succeeded);
        }

        // ---- Staff who ask ------------------------------------------------------------------------------------------------------

        /// <summary>The burnout window opened (the warning was ignored, or timed out): an officer on site asks to see the warden at once; one at home, when they next arrive (<see cref="Notify_Arrived"/>).</summary>
        public static void Notify_BurnoutWindow(Pawn p, CompStaff sc) => RaiseBurnout(p, sc);

        /// <summary>They are back through the gate for their shift (<see cref="StaffCommute.Arrive"/>).</summary>
        public static void Notify_Arrived(Pawn p, CompStaff sc) => RaiseBurnout(p, sc);

        private static bool RaiseBurnout(Pawn p, CompStaff sc)
        {
            if (sc == null || !InBurnoutWindow(sc) || RollSpent(sc) || !CanAsk(p)) return false;
            return WardenAsks.RaiseStaff(p, StaffAskReason.Burnout);
        }

        /// <summary>Passed over for promotion (the warden said "not now", and did not leave the letter to time out): an officer on site asks why.</summary>
        public static void Notify_PassedOver(Pawn p)
        {
            if (CanAsk(p)) WardenAsks.RaiseStaff(p, StaffAskReason.PassedOver);
        }

        /// <summary>Their night shifts reached the run that is resented (<see cref="Roster.NightsAgainAfter"/>): the first day of it, and not again every day after.</summary>
        public static void Notify_NightsRun(Pawn p)
        {
            if (CanAsk(p)) WardenAsks.RaiseStaff(p, StaffAskReason.Nights);
        }

        /// <summary>An officer is back on site after an injury, the case answered (see <see cref="HurtOnDuty.ReadyForBackAsk"/>).</summary>
        public static bool Notify_BackFromInjury(Pawn p) => CanAsk(p) && WardenAsks.RaiseStaff(p, StaffAskReason.BackFromInjury);

        /// <summary>
        /// Hourly, a pass over the staff on site for the asks that stand on a state and not on a moment: an officer whose burnout window is running with the roll not spent asks unless the burnout request is open
        /// already (an old save's window, a window that opened while they were off the map or asleep, a request that closed with the officer's leave: and it takes the place of a lesser request, burnout outranks),
        /// and one back from an injury whose case was answered and who has not asked about it yet asks again when no request of theirs is open (the burnout's took its place, or they could not be talked to).
        /// </summary>
        public static void HourlyRaise(Map map, PrisonMap pm)
        {
            if (pm == null || HourlyRaiseOff) return;
            IReadOnlyList<Pawn> colonists = map.mapPawns.FreeColonistsSpawned;
            for (int i = 0; i < colonists.Count; i++)
            {
                Pawn p = colonists[i];
                if (p.GetComp<CompStaff>() is not { role: not null } sc) continue;
                WardenAsk open = WardenAsks.Of(pm, p.thingIDNumber);
                if (InBurnoutWindow(sc) && open is not { staff: true, staffReason: StaffAskReason.Burnout } && RaiseBurnout(p, sc)) continue;
                if (open == null) HurtOnDuty.ReadyForBackAsk(p, sc);
            }
        }

        /// <summary>What they ask about, in the words of Intel's row (the warden knows all of it).</summary>
        public static string AskText(Pawn p, WardenAsk a)
        {
            switch (a.staffReason)
            {
                case StaffAskReason.Burnout:
                    return "RP_Ask_Staff_Burnout".Translate(p.GetComp<CompStaff>() is { } sc && InBurnoutWindow(sc) ? DaysLeft(sc) : 0).Resolve();
                case StaffAskReason.BackFromInjury:
                    return "RP_Ask_Staff_Back".Translate().Resolve();
                case StaffAskReason.PassedOver:
                    return "RP_Ask_Staff_PassedOver".Translate().Resolve();
                default:
                    return "RP_Ask_Staff_Nights".Translate(Roster.NightsAgainAfter).Resolve();
            }
        }

        /// <summary>For the saveload snapshot: the officers with a word's trace on them.</summary>
        public static string Describe(Map map) =>
            string.Join(",", StaffCommute.AllStaff(map).OrderBy(p => p.thingIDNumber)
                .Where(p => p.GetComp<CompStaff>() is { } sc && (sc.wardenWordTick != -1 || sc.praiseTick != -1 || sc.burnoutTalkedTick != -1 || sc.upheldCountAtLastReprimand != 0 || sc.lastUpheldRiseTick != -1))
                .Select(p => { CompStaff sc = p.GetComp<CompStaff>(); return $"{p.thingIDNumber}:{sc.wardenWordTick}:{sc.praiseTick}:{sc.burnoutTalkedTick}:{sc.upheldCountAtLastReprimand}:{sc.lastUpheldRiseTick}"; }));
    }

    /// <summary>The warden's half of the talk: go to the officer, have them held, stand with them, and say it (or, when the officer is called away or the order is stale, nothing is said and nothing is spent).</summary>
    public class JobDriver_WardenWordStaff : JobDriver
    {
        private Pawn Officer => job.targetA.Thing as Pawn;

        public override bool TryMakePreToilReservations(bool errorOnFailed) => true;

        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDespawnedOrNull(TargetIndex.A);
            this.FailOn(() => !StaffWords.CanTalkTo(Officer));
            // (The warden is looked at as the officer is, from the start: a warden who is down, held, at another ability or in the cooldown does not go. The talk is the warden's own job, which is not "busy".)
            this.FailOn(() => !StaffWords.WardenCanSay(pawn, pawn.GetComp<CompStaff>()));
            // (An alarm the officer would be sent to ends the talk, as it ends a staff break: the think tree is not asked during a long job. Nothing is said or spent.)
            AddEndCondition(() => pawn.IsHashIntervalTick(StaffWords.AlarmCheckTicks) && StaffWords.CalledAway(Officer) ? JobCondition.Incompletable : JobCondition.Ongoing);
            // (However the job ends - the word said, the talk cut off, the warden called away - the officer is let go.)
            AddFinishAction(_ => StaffWords.Release(Officer));
            yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.Touch);
            // (The officer is held for the talk from here: their half is the paired job, and the talk below fails if it ends before the word is said.)
            Toil hold = ToilMaker.MakeToil("WardenHoldsTheOfficer");
            hold.initAction = () =>
            {
                if (!StaffWords.Hold(pawn, Officer)) pawn.jobs.EndCurrentJob(JobCondition.Incompletable);
            };
            hold.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return hold;
            Toil talk = Toils_General.Wait(JobDriver_WardenWord.TalkTicks);
            talk.FailOn(() => Officer.CurJobDef != RPStaffWordDefOf.RP_HearTheWarden || !pawn.Position.InHorDistOf(Officer.Position, JobDriver_WardenWord.StayWithin));
            talk.socialMode = RandomSocialMode.Off;
            yield return talk;
            Toil done = ToilMaker.MakeToil("WardenSaidItToTheOfficer");
            done.initAction = () =>
            {
                StaffWords.Say(pawn, Officer, (StaffWord)job.count);
                StaffWords.Release(Officer);
            };
            done.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return done;
        }
    }

    /// <summary>
    /// The officer's half: stand facing the warden for the talk and no longer than the talk and its grace. Not a casual job (the work list does not turn them away). The think tree is not asked during a long
    /// job, so the alarm the guard AI would send them to is looked for here (<see cref="StaffWords.CalledAway"/>, every <see cref="StaffWords.AlarmCheckTicks"/> ticks, as a staff break does) and ends it. It ends at
    /// once when the warden's own job is no longer the talk with them, and when the officer cannot be talked to any more (downed, drafted, in a mental state, on leave, let go).
    /// </summary>
    public class JobDriver_HearTheWarden : JobDriver
    {
        private Pawn Warden => job.targetA.Thing as Pawn;

        public override bool TryMakePreToilReservations(bool errorOnFailed) => true;

        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDespawnedOrNull(TargetIndex.A);
            this.FailOn(() => !StaffWords.CanTalkTo(pawn));
            AddEndCondition(() => pawn.IsHashIntervalTick(StaffWords.AlarmCheckTicks) && StaffWords.CalledAway(pawn) ? JobCondition.InterruptOptional : JobCondition.Ongoing);
            Toil wait = Toils_General.Wait(JobDriver_WardenWord.TalkTicks + StaffWords.HoldGraceTicks, TargetIndex.A);
            wait.AddPreTickAction(() =>
            {
                if (!StaffWords.Talking(Warden, pawn)) ReadyForNextToil();
            });
            wait.socialMode = RandomSocialMode.Off;
            yield return wait;
        }
    }
}
