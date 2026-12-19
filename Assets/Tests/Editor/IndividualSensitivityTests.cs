using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Kinesis.Core;
using NUnit.Framework;
using UnityEngine;

namespace Kinesis.Tests
{
    public class IndividualSensitivityTests
    {
        private const SkillId Flick = SkillId.VAL_FLICK_CONFIRM;
        private const SkillId Track = SkillId.OW_REACTIVE_STRAFE;
        private static readonly DateTime Epoch = new DateTime(2026, 2, 1, 13, 0, 0, DateTimeKind.Utc);

        private static UserProfile MakeProfile(SkillId target, TrainingFocus focus = TrainingFocus.Mixed, int minutes = 20)
        {
            var p = new UserProfile();
            p.settings.trainingFocus = focus;
            p.settings.sessionDurationMinutes = minutes;
            p.settings.allowSensVariability = false;
            Assert.IsTrue(IndividualStudy.Enroll(p, target, Epoch));
            return p;
        }

        private static StudyDay MakeMeasuredDay(
            SkillId target,
            int index,
            StudyArm arm,
            int targetUnits,
            float accuracy = 0.80f,
            float followAccuracy = 0.80f,
            int? phaseOverride = null,
            double hoursGap = 24.0,
            float practiceSec = 100f,
            int? changesOverride = null)
        {
            float baseline;
            float follow;
            if (target == Track)
            {
                // change = follow - baseline = targetUnits / 200.0
                baseline = 0.50f;
                follow = (float)(0.50 + targetUnits / 200.0);
            }
            else
            {
                // 2 * (follow - baseline) / (follow + baseline) = targetUnits / 200.0 = c
                // With baseline = 1.0: follow = (2 + c) / (2 - c)
                double c = targetUnits / 200.0;
                baseline = 1.0f;
                follow = (float)((2.0 + c) / (2.0 - c));
            }

            var open = Epoch.AddDays(index);
            var close = open.AddMinutes(20);
            var ret = close.AddHours(hoursGap);

            var day = new StudyDay
            {
                visit = index + 1,
                session = index + 1,
                phase = phaseOverride ?? (index % 4),
                blocks = 1,
                changes = changesOverride ?? (arm == StudyArm.Live ? 2 : 0),
                openTicks = open.Ticks,
                closeTicks = close.Ticks,
                returnTicks = ret.Ticks,
                arm = arm,
                outcome = StudyOutcome.Measured,
                baseline = baseline,
                follow = follow,
                accuracy = accuracy,
                followAccuracy = followAccuracy,
                planned = practiceSec,
                practice = practiceSec
            };

            Assert.AreEqual(targetUnits, IndividualAnalysis.Units(target, day),
                "Helper must reproduce exact target Units for " + target + " units=" + targetUnits);
            return day;
        }

        private static StudyDay MakeMissingDay(int index, StudyArm arm, StudyOutcome reason)
        {
            var open = Epoch.AddDays(index);
            var close = open.AddMinutes(20);
            return new StudyDay
            {
                visit = index + 1,
                session = index + 1,
                phase = index % 4,
                blocks = 1,
                changes = arm == StudyArm.Live ? 2 : 0,
                openTicks = open.Ticks,
                closeTicks = close.Ticks,
                returnTicks = 0,
                arm = arm,
                outcome = reason,
                baseline = 0.5f,
                follow = 0f,
                accuracy = 0.8f,
                followAccuracy = 0f,
                planned = 100f,
                practice = 100f
            };
        }

        private static IndividualRun BuildClosedRun(
            SkillId target,
            int[] liveUnits,
            int[] stableUnits,
            StudyOutcome[] liveLosses,
            StudyOutcome[] stableLosses,
            float liveFollowAcc = 0.80f,
            float stableFollowAcc = 0.80f,
            bool invertSecondHalf = false)
        {
            int total = liveUnits.Length + stableUnits.Length + liveLosses.Length + stableLosses.Length;
            Assert.AreEqual(IndividualStudy.Limit, total, "Closed run builder expects 32 draws total.");

            var p = MakeProfile(target);
            var run = IndividualStudy.Latest(p);

            // Interleave arms across halves so phases and halves stay balanced when possible
            var liveItems = new List<(bool measured, int units, StudyOutcome loss)>();
            foreach (var u in liveUnits) liveItems.Add((true, u, StudyOutcome.Measured));
            foreach (var l in liveLosses) liveItems.Add((false, 0, l));

            var stableItems = new List<(bool measured, int units, StudyOutcome loss)>();
            foreach (var u in stableUnits) stableItems.Add((true, u, StudyOutcome.Measured));
            foreach (var l in stableLosses) stableItems.Add((false, 0, l));

            int li = 0, si = 0;
            for (int i = 0; i < IndividualStudy.Limit; i++)
            {
                bool pickLive;
                if (li >= liveItems.Count) pickLive = false;
                else if (si >= stableItems.Count) pickLive = true;
                else pickLive = (i % 2 == 0) ^ ((i / 4) % 2 == 0);

                if (pickLive)
                {
                    var item = liveItems[li++];
                    if (item.measured)
                    {
                        int u = invertSecondHalf && i >= 16 ? -item.units : item.units;
                        run.days.Add(MakeMeasuredDay(target, i, StudyArm.Live, u, 0.80f, liveFollowAcc));
                    }
                    else
                    {
                        run.days.Add(MakeMissingDay(i, StudyArm.Live, item.loss));
                    }
                }
                else
                {
                    var item = stableItems[si++];
                    if (item.measured)
                    {
                        int u = invertSecondHalf && i >= 16 ? -item.units : item.units;
                        run.days.Add(MakeMeasuredDay(target, i, StudyArm.Stable, u, 0.80f, stableFollowAcc));
                    }
                    else
                    {
                        run.days.Add(MakeMissingDay(i, StudyArm.Stable, item.loss));
                    }
                }
            }

            run.visits = IndividualStudy.Limit;
            run.status = StudyStatus.Closed;
            run.ended = Epoch.AddDays(33).Ticks;
            return run;
        }

        private sealed class DecimalOracleResult
        {
            public decimal uL, uS, diffD, lower, upper;
            public int sign;
            public decimal[] advGrid;
            public TippingStatus marginStatus;
            public decimal marginDelta;
            public TippingStatus zeroStatus;
            public decimal zeroDelta;
        }

        private static DecimalOracleResult ComputeDecimalOracle(IndividualRun run)
        {
            decimal bound = 0.5m * IndividualAnalysis.Bound;
            decimal margin = run.target == Flick ? 4m : 3m;

            int nL = 0, mL = 0, nS = 0, mS = 0;
            decimal sL = 0m, sS = 0m;
            foreach (var d in run.days)
            {
                if (d.arm == StudyArm.Live)
                {
                    nL++;
                    if (d.outcome == StudyOutcome.Measured) sL += 0.5m * IndividualAnalysis.Units(run.target, d);
                    else mL++;
                }
                else
                {
                    nS++;
                    if (d.outcome == StudyOutcome.Measured) sS += 0.5m * IndividualAnalysis.Units(run.target, d);
                    else mS++;
                }
            }

            int kL = nL - mL;
            int kS = nS - mS;
            decimal uL = sL / kL;
            decimal uS = sS / kS;
            decimal diffD = uL - uS;

            // Exact tie check using cross multiplication to avoid decimal rounding artifacts on 1/3, 1/7, etc.
            long uSumL = (long)(sL * 2m);
            long uSumS = (long)(sS * 2m);
            int sign = Math.Sign(uSumL * kS - uSumS * kL);

            decimal lower = (sL + mL * (-bound)) / nL - (sS + mS * bound) / nS;
            decimal upper = (sL + mL * bound) / nL - (sS + mS * (-bound)) / nS;

            var oracle = new DecimalOracleResult
            {
                uL = uL,
                uS = uS,
                diffD = sign == 0 ? 0m : diffD,
                lower = lower,
                upper = upper,
                sign = sign
            };

            bool hasLosses = (mL + mS) > 0;
            if (sign == 0)
            {
                oracle.marginStatus = hasLosses ? TippingStatus.InitialTie : TippingStatus.NoMissingData;
                oracle.zeroStatus = oracle.marginStatus;
                return oracle;
            }

            oracle.advGrid = new decimal[81];
            int firstMargin = -1;
            int firstZero = -1;

            for (int step = 0; step <= 80; step++)
            {
                decimal delta = 0.5m * step;
                decimal xL = Math.Max(-bound, Math.Min(bound, uL - sign * delta));
                decimal xS = Math.Max(-bound, Math.Min(bound, uS + sign * delta));
                decimal muL = (sL + mL * xL) / nL;
                decimal muS = (sS + mS * xS) / nS;
                decimal adv = sign * (muL - muS);
                oracle.advGrid[step] = adv;

                if (hasLosses)
                {
                    // Use tiny 1e-24 tolerance for decimal repeating fractions (e.g. 1/15)
                    if (firstMargin < 0 && adv < margin - 1e-24m) firstMargin = step;
                    if (firstZero < 0 && adv <= 1e-24m) firstZero = step;
                }
            }

            if (!hasLosses)
            {
                oracle.marginStatus = TippingStatus.NoMissingData;
                oracle.zeroStatus = TippingStatus.NoMissingData;
            }
            else
            {
                if (firstMargin == 0) { oracle.marginStatus = TippingStatus.AlreadyBelowAtOrigin; oracle.marginDelta = 0m; }
                else if (firstMargin > 0) { oracle.marginStatus = TippingStatus.Reached; oracle.marginDelta = 0.5m * firstMargin; }
                else { oracle.marginStatus = TippingStatus.Unreachable; }

                if (firstZero >= 0) { oracle.zeroStatus = TippingStatus.Reached; oracle.zeroDelta = 0.5m * firstZero; }
                else { oracle.zeroStatus = TippingStatus.Unreachable; }
            }

            return oracle;
        }

        private static void AssertNoNaNOrInfinity(IndividualSensitivityReport r)
        {
            Assert.IsFalse(double.IsNaN(r.scoreBound) || double.IsInfinity(r.scoreBound));
            Assert.IsFalse(double.IsNaN(r.deltaStep) || double.IsInfinity(r.deltaStep));
            Assert.IsFalse(double.IsNaN(r.deltaMax) || double.IsInfinity(r.deltaMax));
            Assert.IsFalse(double.IsNaN(r.practicalMargin) || double.IsInfinity(r.practicalMargin));
            Assert.IsFalse(double.IsNaN(r.liveObservedSum) || double.IsInfinity(r.liveObservedSum));
            Assert.IsFalse(double.IsNaN(r.stableObservedSum) || double.IsInfinity(r.stableObservedSum));
            Assert.IsFalse(double.IsNaN(r.liveObservedMean) || double.IsInfinity(r.liveObservedMean));
            Assert.IsFalse(double.IsNaN(r.stableObservedMean) || double.IsInfinity(r.stableObservedMean));
            Assert.IsFalse(double.IsNaN(r.observedDifference) || double.IsInfinity(r.observedDifference));
            Assert.IsFalse(double.IsNaN(r.extremeLowerBound) || double.IsInfinity(r.extremeLowerBound));
            Assert.IsFalse(double.IsNaN(r.extremeUpperBound) || double.IsInfinity(r.extremeUpperBound));
            Assert.IsFalse(double.IsNaN(r.liveCounts.missingProportion) || double.IsInfinity(r.liveCounts.missingProportion));
            Assert.IsFalse(double.IsNaN(r.stableCounts.missingProportion) || double.IsInfinity(r.stableCounts.missingProportion));
            Assert.IsFalse(double.IsNaN(r.totalCounts.missingProportion) || double.IsInfinity(r.totalCounts.missingProportion));
            Assert.IsFalse(double.IsNaN(r.belowPracticalMargin.delta) || double.IsInfinity(r.belowPracticalMargin.delta));
            Assert.IsFalse(double.IsNaN(r.belowPracticalMargin.advantageAtDelta) || double.IsInfinity(r.belowPracticalMargin.advantageAtDelta));
            Assert.IsFalse(double.IsNaN(r.zeroOrReversal.delta) || double.IsInfinity(r.zeroOrReversal.delta));
            Assert.IsFalse(double.IsNaN(r.zeroOrReversal.advantageAtDelta) || double.IsInfinity(r.zeroOrReversal.advantageAtDelta));
            foreach (var pt in r.deltaGrid)
            {
                Assert.IsFalse(double.IsNaN(pt.delta) || double.IsInfinity(pt.delta));
                Assert.IsFalse(double.IsNaN(pt.assumedLiveMissingMean) || double.IsInfinity(pt.assumedLiveMissingMean));
                Assert.IsFalse(double.IsNaN(pt.assumedStableMissingMean) || double.IsInfinity(pt.assumedStableMissingMean));
                Assert.IsFalse(double.IsNaN(pt.completeLiveMean) || double.IsInfinity(pt.completeLiveMean));
                Assert.IsFalse(double.IsNaN(pt.completeStableMean) || double.IsInfinity(pt.completeStableMean));
                Assert.IsFalse(double.IsNaN(pt.signedDifference) || double.IsInfinity(pt.signedDifference));
                Assert.IsFalse(double.IsNaN(pt.alignedAdvantage) || double.IsInfinity(pt.alignedAdvantage));
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ManualTrackingExample_LiveFavoredAndSwappedArms(bool swapArms)
        {
            // Mandatory manual example from DELEGACAO_02:
            // 16 draws per arm, 1 loss per arm, 15 measured with mean +5 vs 0 (and swapped 0 vs +5).
            int[] plusFive = Enumerable.Repeat(10, 15).ToArray(); // 10 * 0.5 = +5.0 pp
            int[] zero = Enumerable.Repeat(0, 15).ToArray();      // 0 * 0.5 = 0.0 pp

            var run = BuildClosedRun(
                Track,
                liveUnits: swapArms ? zero : plusFive,
                stableUnits: swapArms ? plusFive : zero,
                liveLosses: new[] { StudyOutcome.Interrupted },
                stableLosses: new[] { StudyOutcome.OutsideWindow });

            var official = IndividualAnalysis.Describe(run);
            Assert.IsTrue(official.evaluated);
            Assert.AreEqual(30, official.measured);
            Assert.AreEqual(2, official.missing);
            Assert.AreEqual(2.1875, official.worstMargin, 1e-12);

            var sens = IndividualSensitivity.Analyze(run, official);
            AssertNoNaNOrInfinity(sens);

            Assert.AreEqual(SensitivityAvailability.Available, sens.availability);
            Assert.IsTrue(sens.countsAvailable);
            Assert.IsTrue(sens.scenariosComputed);
            Assert.AreEqual("pontos percentuais de contato", sens.outcomeUnit);
            Assert.AreEqual(3.0, sens.practicalMargin, 1e-12);
            Assert.IsFalse(sens.isFlickPrimaryOnlyCaveat);

            // Counts per arm
            Assert.AreEqual(16, sens.liveCounts.drawn);
            Assert.AreEqual(15, sens.liveCounts.measured);
            Assert.AreEqual(1, sens.liveCounts.missing);
            Assert.AreEqual(1.0 / 16.0, sens.liveCounts.missingProportion, 1e-12);
            Assert.AreEqual(1, sens.liveCounts.interrupted);
            Assert.AreEqual(16, sens.stableCounts.drawn);
            Assert.AreEqual(15, sens.stableCounts.measured);
            Assert.AreEqual(1, sens.stableCounts.missing);
            Assert.AreEqual(1.0 / 16.0, sens.stableCounts.missingProportion, 1e-12);
            Assert.AreEqual(1, sens.stableCounts.outsideWindow);

            // Observed contrast & extreme bounds
            double expectedD = swapArms ? -5.0 : 5.0;
            double expectedLow = swapArms ? -7.1875 : 2.1875;
            double expectedHigh = swapArms ? -2.1875 : 7.1875;
            Assert.AreEqual(expectedD, sens.observedDifference, 1e-12);
            Assert.AreEqual(expectedD, sens.referenceScenario.signedDifference, 1e-12);
            Assert.AreEqual(swapArms ? -1 : 1, sens.observedSign);
            Assert.AreEqual(expectedLow, sens.extremeLowerBound, 1e-12);
            Assert.AreEqual(expectedHigh, sens.extremeUpperBound, 1e-12);
            Assert.IsTrue(sens.worstMarginMatchesExtreme);

            // Equivalence with worstMargin in both directions
            if (!swapArms) Assert.AreEqual(official.worstMargin, sens.extremeLowerBound, 1e-12);
            else Assert.AreEqual(official.worstMargin, -sens.extremeUpperBound, 1e-12);

            // Grid checkpoints: delta = 0, delta = 3 (practical margin), delta = 16, delta = 16.5, delta = 40
            Assert.IsTrue(sens.hasDeltaGrid);
            Assert.AreEqual(81, sens.deltaGrid.Count);
            Assert.AreEqual(0.0, sens.atOrigin.delta, 1e-12);
            Assert.AreEqual(5.0, sens.atOrigin.alignedAdvantage, 1e-12);
            Assert.AreEqual(3.0, sens.atPracticalMargin.delta, 1e-12);
            Assert.AreEqual(4.625, sens.atPracticalMargin.alignedAdvantage, 1e-12);
            Assert.AreEqual(40.0, sens.atMaxDelta.delta, 1e-12);
            Assert.AreEqual(2.1875, sens.atMaxDelta.alignedAdvantage, 1e-12);

            // Explicit equality at delta = 16 -> A(16) == 3.0 still meets practical margin
            var at16 = sens.deltaGrid[32];
            var at16_5 = sens.deltaGrid[33];
            Assert.AreEqual(16.0, at16.delta, 1e-12);
            Assert.AreEqual(3.0, at16.alignedAdvantage, 1e-12);
            Assert.AreEqual(16.5, at16_5.delta, 1e-12);
            Assert.AreEqual(47.0 / 16.0, at16_5.alignedAdvantage, 1e-12);

            // First step strictly below 3 is 16.5; no reversal possible
            Assert.AreEqual(TippingStatus.Reached, sens.belowPracticalMargin.status);
            Assert.IsTrue(sens.belowPracticalMargin.hasDelta);
            Assert.AreEqual(16.5, sens.belowPracticalMargin.delta, 1e-12);
            Assert.AreEqual(47.0 / 16.0, sens.belowPracticalMargin.advantageAtDelta, 1e-12);

            Assert.AreEqual(TippingStatus.Unreachable, sens.zeroOrReversal.status);
            Assert.IsFalse(sens.zeroOrReversal.hasDelta);
        }

        [Test]
        public void ExactEqualityAtPracticalMargin_WithPrimeDenominators_StillMeetsMargin()
        {
            // Hand-calculated non-power-of-two / prime denominator test:
            // Tracking (margin = 3):
            // Live: n_L = 15, m_L = 0, k_L = 15, uSum_L = 152 (13 days at +10 units, 2 days at +11 units) -> u_L = 76/15
            // Stable: n_S = 17, m_S = 2, k_S = 15, uSum_S = 2 (13 days at 0 units, 2 days at +1 unit) -> u_S = 1/15
            // D = 76/15 - 1/15 = 5.0 exactly.
            // At delta = 17.0: x_S = 1/15 + 17 = 256/15, mu_S = (1 + 2*256/15)/17 = 527/255 = 31/15.
            // A(17.0) = 76/15 - 31/15 = 45/15 = 3.0 EXACTLY (still meets margin 3!).
            // First step strictly below 3 must be delta = 17.5!
            var liveUnits = Enumerable.Repeat(10, 13).Concat(new[] { 11, 11 }).ToArray();
            var stableUnits = Enumerable.Repeat(0, 13).Concat(new[] { 1, 1 }).ToArray();

            var run = BuildClosedRun(
                Track,
                liveUnits: liveUnits,
                stableUnits: stableUnits,
                liveLosses: Array.Empty<StudyOutcome>(),
                stableLosses: new[] { StudyOutcome.Interrupted, StudyOutcome.Incomplete });

            var sens = IndividualSensitivity.Analyze(run);
            AssertNoNaNOrInfinity(sens);
            Assert.AreEqual(76.0 / 15.0, sens.liveObservedMean, 1e-12, "Observed mean must preserve internal precision without 0.5 rounding.");
            Assert.AreEqual(1.0 / 15.0, sens.stableObservedMean, 1e-12, "Observed mean must preserve internal precision without 0.5 rounding.");
            Assert.AreEqual(5.0, sens.observedDifference, 1e-12);
            Assert.AreEqual(17.0, sens.deltaGrid[34].delta, 1e-12);
            Assert.AreEqual(3.0, sens.deltaGrid[34].alignedAdvantage, 1e-12);
            Assert.AreEqual(TippingStatus.Reached, sens.belowPracticalMargin.status);
            Assert.AreEqual(17.5, sens.belowPracticalMargin.delta, 1e-12);
            Assert.Less(sens.belowPracticalMargin.advantageAtDelta, 3.0);
        }

        [TestCase(Track)]
        [TestCase(Flick)]
        public void ExactEqualityAtOrigin_StillMeetsPracticalMargin_TipsAtHalfStep(SkillId target)
        {
            // |D| == practicalMargin (3.0 in tracking, 4.0 in flick) at delta = 0 must NOT be AlreadyBelowAtOrigin;
            // equality still meets the practical margin, so the first step strictly below is delta = 0.5.
            int units = target == Flick ? 8 : 6; // 8*0.5 = 4.0, 6*0.5 = 3.0
            var run = BuildClosedRun(
                target,
                liveUnits: Enumerable.Repeat(units, 15).ToArray(),
                stableUnits: Enumerable.Repeat(0, 15).ToArray(),
                liveLosses: new[] { StudyOutcome.Interrupted },
                stableLosses: new[] { StudyOutcome.OutsideWindow });

            // Also include extra visits without draws (e.g., 40 total visits, 32 actual draws):
            // sessions without a draw must not enter drawn/missing counts.
            run.visits = 40;
            for (int i = 0; i < run.days.Count; i++) run.days[i].visit = i + (i >= 10 ? 9 : 1);

            var sens = IndividualSensitivity.Analyze(run);
            AssertNoNaNOrInfinity(sens);
            Assert.AreEqual(32, sens.totalCounts.drawn, "Sessions without a draw must not enter counts.");
            Assert.AreEqual(30, sens.totalCounts.measured);
            Assert.AreEqual(2, sens.totalCounts.missing);
            Assert.AreEqual(target == Flick ? 4.0 : 3.0, sens.atOrigin.alignedAdvantage, 1e-12);
            Assert.AreEqual(TippingStatus.Reached, sens.belowPracticalMargin.status);
            Assert.AreEqual(0.5, sens.belowPracticalMargin.delta, 1e-12);
            Assert.Less(sens.belowPracticalMargin.advantageAtDelta, sens.practicalMargin);
        }

        [TestCase(Track, false)]
        [TestCase(Track, true)]
        [TestCase(Flick, false)]
        [TestCase(Flick, true)]
        public void ZeroLosses_BoundsCoincideWithD_AndTippingInapplicable(SkillId target, bool negativeD)
        {
            int[] high = Enumerable.Repeat(12, 16).ToArray(); // +6.0
            int[] low = Enumerable.Repeat(2, 16).ToArray();   // +1.0

            var run = BuildClosedRun(
                target,
                liveUnits: negativeD ? low : high,
                stableUnits: negativeD ? high : low,
                liveLosses: Array.Empty<StudyOutcome>(),
                stableLosses: Array.Empty<StudyOutcome>());

            var official = IndividualAnalysis.Describe(run);
            var sens = IndividualSensitivity.Analyze(run, official);
            AssertNoNaNOrInfinity(sens);

            double expectedD = negativeD ? -5.0 : 5.0;
            Assert.AreEqual(0, sens.totalCounts.missing);
            Assert.AreEqual(0.0, sens.totalCounts.missingProportion, 1e-12);
            Assert.AreEqual(expectedD, sens.observedDifference, 1e-12);
            Assert.AreEqual(expectedD, sens.extremeLowerBound, 1e-12);
            Assert.AreEqual(expectedD, sens.extremeUpperBound, 1e-12);
            Assert.IsTrue(sens.worstMarginMatchesExtreme);
            Assert.AreEqual(TippingStatus.NoMissingData, sens.belowPracticalMargin.status);
            Assert.IsFalse(sens.belowPracticalMargin.hasDelta);
            Assert.AreEqual(TippingStatus.NoMissingData, sens.zeroOrReversal.status);
            Assert.IsFalse(sens.zeroOrReversal.hasDelta);
            Assert.AreEqual(target == Flick, sens.isFlickPrimaryOnlyCaveat);
            Assert.AreEqual(target == Flick ? 4.0 : 3.0, sens.atPracticalMargin.delta, 1e-12);
            Assert.AreEqual(5.0, sens.atMaxDelta.alignedAdvantage, 1e-12);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void InitialTie_DoesNotChooseDirection_WithOrWithoutLosses(bool withLosses)
        {
            // Unequal measured counts with exact rational tie:
            // withLosses: Live 18 measured (uSum=12 -> u=1/3) + 1 loss = 19; Stable 12 measured (uSum=8 -> u=1/3) + 1 loss = 13 -> 30 measured
            // withoutLosses: Live 20 measured (uSum=10 -> u=0.25); Stable 12 measured (uSum=6 -> u=0.25) -> 32 measured
            int[] liveUnits = withLosses
                ? Enumerable.Repeat(0, 12).Concat(Enumerable.Repeat(2, 6)).ToArray()
                : Enumerable.Repeat(0, 15).Concat(Enumerable.Repeat(2, 5)).ToArray();
            int[] stableUnits = withLosses
                ? Enumerable.Repeat(0, 8).Concat(Enumerable.Repeat(2, 4)).ToArray()
                : Enumerable.Repeat(0, 9).Concat(Enumerable.Repeat(2, 3)).ToArray();

            var run = BuildClosedRun(
                Track,
                liveUnits: liveUnits,
                stableUnits: stableUnits,
                liveLosses: withLosses ? new[] { StudyOutcome.Interrupted } : Array.Empty<StudyOutcome>(),
                stableLosses: withLosses ? new[] { StudyOutcome.Settings } : Array.Empty<StudyOutcome>());

            var sens = IndividualSensitivity.Analyze(run);
            AssertNoNaNOrInfinity(sens);

            Assert.IsTrue(sens.scenariosComputed);
            Assert.IsTrue(sens.isInitialTie);
            Assert.AreEqual(0.0, sens.observedDifference, 1e-12);
            Assert.AreEqual(0, sens.observedSign);
            Assert.AreEqual("Tie", sens.observedDirectionCode);
            Assert.IsFalse(sens.hasDeltaGrid);
            Assert.IsEmpty(sens.deltaGrid);
            Assert.IsFalse(sens.atOrigin.available);

            if (withLosses)
            {
                Assert.Less(sens.extremeLowerBound, 0.0);
                Assert.Greater(sens.extremeUpperBound, 0.0);
                Assert.AreEqual(TippingStatus.InitialTie, sens.belowPracticalMargin.status);
                Assert.AreEqual(TippingStatus.InitialTie, sens.zeroOrReversal.status);
            }
            else
            {
                Assert.AreEqual(0.0, sens.extremeLowerBound, 1e-12);
                Assert.AreEqual(0.0, sens.extremeUpperBound, 1e-12);
                Assert.AreEqual(TippingStatus.NoMissingData, sens.belowPracticalMargin.status);
                Assert.AreEqual(TippingStatus.NoMissingData, sens.zeroOrReversal.status);
            }
        }

        [TestCase(Track, false)]
        [TestCase(Track, true)]
        [TestCase(Flick, false)]
        [TestCase(Flick, true)]
        public void ExactZeroCrossing_AndAlreadyBelowMarginAtOrigin(SkillId target, bool swapArms)
        {
            // 16 draws/arm, 1 loss/arm, observed means +2.0 vs 0.0 (D = +2.0, below margin 3 and 4).
            // A(delta) = (30 + (2 - delta))/16 - delta/16 = 2 - delta/8 -> hits 0.0 EXACTLY at delta = 16.0!
            int[] plusTwo = Enumerable.Repeat(4, 15).ToArray(); // 4 * 0.5 = +2.0
            int[] zero = Enumerable.Repeat(0, 15).ToArray();

            var run = BuildClosedRun(
                target,
                liveUnits: swapArms ? zero : plusTwo,
                stableUnits: swapArms ? plusTwo : zero,
                liveLosses: new[] { StudyOutcome.Incomplete },
                stableLosses: new[] { StudyOutcome.OtherTraining });

            var sens = IndividualSensitivity.Analyze(run);
            AssertNoNaNOrInfinity(sens);

            Assert.AreEqual(TippingStatus.AlreadyBelowAtOrigin, sens.belowPracticalMargin.status);
            Assert.IsTrue(sens.belowPracticalMargin.hasDelta);
            Assert.AreEqual(0.0, sens.belowPracticalMargin.delta, 1e-12);
            Assert.AreEqual(2.0, sens.belowPracticalMargin.advantageAtDelta, 1e-12);

            Assert.AreEqual(TippingStatus.Reached, sens.zeroOrReversal.status);
            Assert.IsTrue(sens.zeroOrReversal.hasDelta);
            Assert.AreEqual(16.0, sens.zeroOrReversal.delta, 1e-12);
            Assert.AreEqual(0.0, sens.zeroOrReversal.advantageAtDelta, 1e-12);
            Assert.Less(sens.deltaGrid[33].alignedAdvantage, 0.0);
        }

        [TestCase("one_arm_live", Track, false)]
        [TestCase("one_arm_stable", Flick, true)]
        [TestCase("unequal_prime_arms", Track, false)]
        [TestCase("unequal_prime_arms", Flick, true)]
        [TestCase("saturation_high", Flick, false)]
        [TestCase("saturation_low", Track, true)]
        [TestCase("strict_zero_crossing", Flick, false)]
        [TestCase("strict_zero_crossing", Track, true)]
        [TestCase("unreachable_margin", Flick, false)]
        [TestCase("unreachable_margin", Track, true)]
        public void MatchesIndependentDecimalOracle_AndMonotonicity_AcrossScenarios(string scenario, SkillId target, bool swap)
        {
            int[] liveU, stableU;
            StudyOutcome[] liveL, stableL;

            switch (scenario)
            {
                case "one_arm_live":
                    liveU = Enumerable.Repeat(14, 13).ToArray();   // +7.0, 13 measured + 3 lost = 16
                    stableU = Enumerable.Repeat(2, 16).ToArray();  // +1.0, 16 measured + 0 lost = 16
                    liveL = new[] { StudyOutcome.Interrupted, StudyOutcome.OutsideWindow, StudyOutcome.Incomplete };
                    stableL = Array.Empty<StudyOutcome>();
                    break;
                case "one_arm_stable":
                    liveU = Enumerable.Repeat(14, 16).ToArray();
                    stableU = Enumerable.Repeat(2, 13).ToArray();
                    liveL = Array.Empty<StudyOutcome>();
                    stableL = new[] { StudyOutcome.Settings, StudyOutcome.InvalidOpening, StudyOutcome.OtherTraining };
                    break;
                case "unequal_prime_arms":
                    // nL = 19 (17 measured + 2 lost), nS = 13 (11 measured + 2 lost) -> 28 measured total
                    liveU = Enumerable.Range(0, 17).Select(i => 10 + (i % 3)).ToArray();
                    stableU = Enumerable.Range(0, 11).Select(i => -2 + (i % 4)).ToArray();
                    liveL = new[] { StudyOutcome.Interrupted, StudyOutcome.OutsideWindow };
                    stableL = new[] { StudyOutcome.Incomplete, StudyOutcome.OtherTraining };
                    break;
                case "saturation_high":
                    // Near +20 saturation: u_L = +18.5, u_S = +13.0 -> x_S saturates at +20 when delta = 7.0!
                    liveU = Enumerable.Repeat(37, 15).ToArray();
                    stableU = Enumerable.Repeat(26, 14).ToArray();
                    liveL = new[] { StudyOutcome.Interrupted };
                    stableL = new[] { StudyOutcome.OutsideWindow, StudyOutcome.Incomplete };
                    break;
                case "saturation_low":
                    // Near -20 saturation: u_L = -13.0, u_S = -18.5 -> x_L saturates at -20 when delta = 7.0!
                    liveU = Enumerable.Repeat(-26, 14).ToArray();
                    stableU = Enumerable.Repeat(-37, 15).ToArray();
                    liveL = new[] { StudyOutcome.Interrupted, StudyOutcome.Settings };
                    stableL = new[] { StudyOutcome.OutsideWindow };
                    break;
                case "strict_zero_crossing":
                    // 4 losses total (28 measured) with small advantage so A crosses strictly below 0
                    liveU = Enumerable.Repeat(5, 14).ToArray();  // +2.5
                    stableU = Enumerable.Repeat(1, 14).ToArray(); // +0.5 -> D = +2.0
                    liveL = new[] { StudyOutcome.Interrupted, StudyOutcome.OutsideWindow };
                    stableL = new[] { StudyOutcome.Incomplete, StudyOutcome.InvalidOpening };
                    break;
                default: // unreachable_margin
                    // Large advantage +20 vs -20? Use +15 vs -5 with 1 loss -> A(40) >> margin
                    liveU = Enumerable.Repeat(30, 15).ToArray();   // +15.0
                    stableU = Enumerable.Repeat(-10, 16).ToArray(); // -5.0
                    liveL = new[] { StudyOutcome.Interrupted };
                    stableL = Array.Empty<StudyOutcome>();
                    break;
            }

            if (swap)
            {
                var tmpU = liveU; liveU = stableU; stableU = tmpU;
                var tmpL = liveL; liveL = stableL; stableL = tmpL;
            }

            var run = BuildClosedRun(target, liveU, stableU, liveL, stableL);
            var official = IndividualAnalysis.Describe(run);
            Assert.IsTrue(official.evaluated);

            var sens = IndividualSensitivity.Analyze(run, official);
            var oracle = ComputeDecimalOracle(run);
            AssertNoNaNOrInfinity(sens);

            Assert.AreEqual((double)oracle.uL, sens.liveObservedMean, 1e-12);
            Assert.AreEqual((double)oracle.uS, sens.stableObservedMean, 1e-12);
            Assert.AreEqual((double)oracle.diffD, sens.observedDifference, 1e-12);
            Assert.AreEqual((double)oracle.lower, sens.extremeLowerBound, 1e-12);
            Assert.AreEqual((double)oracle.upper, sens.extremeUpperBound, 1e-12);
            Assert.AreEqual(oracle.sign, sens.observedSign);

            // Equivalence with worstMargin in both directions
            Assert.IsTrue(sens.worstMarginMatchesExtreme);
            double fromExtremes = sens.observedSign > 0 ? sens.extremeLowerBound : -sens.extremeUpperBound;
            Assert.AreEqual(official.worstMargin, fromExtremes, 1e-12);
            Assert.AreEqual(official.worstMargin, sens.atMaxDelta.alignedAdvantage, 1e-12);

            // Grid monotonicity and exact match against independent decimal oracle
            Assert.AreEqual(81, sens.deltaGrid.Count);
            for (int step = 0; step <= 80; step++)
            {
                Assert.AreEqual(0.5 * step, sens.deltaGrid[step].delta, 1e-12);
                Assert.AreEqual((double)oracle.advGrid[step], sens.deltaGrid[step].alignedAdvantage, 1e-12,
                    "Mismatch at step=" + step);
                if (step > 0)
                {
                    Assert.LessOrEqual(sens.deltaGrid[step].alignedAdvantage,
                        sens.deltaGrid[step - 1].alignedAdvantage + 1e-15,
                        "A(delta) must be monotonically non-increasing at step=" + step);
                }
            }

            // Tipping thresholds match oracle
            Assert.AreEqual(oracle.marginStatus, sens.belowPracticalMargin.status);
            if (oracle.marginStatus == TippingStatus.Reached || oracle.marginStatus == TippingStatus.AlreadyBelowAtOrigin)
                Assert.AreEqual((double)oracle.marginDelta, sens.belowPracticalMargin.delta, 1e-12);

            Assert.AreEqual(oracle.zeroStatus, sens.zeroOrReversal.status);
            if (oracle.zeroStatus == TippingStatus.Reached)
                Assert.AreEqual((double)oracle.zeroDelta, sens.zeroOrReversal.delta, 1e-12);
        }

        [Test]
        public void SampleSizeThresholds_28Evaluated_27AndUnbalancedShowCountsOnly()
        {
            // 1. Exactly 28 measured (14/14, 4 losses) -> evaluated=true, scenarios computed
            var run28 = BuildClosedRun(
                Flick,
                liveUnits: Enumerable.Repeat(12, 14).ToArray(),
                stableUnits: Enumerable.Repeat(0, 14).ToArray(),
                liveLosses: new[] { StudyOutcome.Interrupted, StudyOutcome.OutsideWindow },
                stableLosses: new[] { StudyOutcome.Incomplete, StudyOutcome.Settings });
            var s28 = IndividualSensitivity.Analyze(run28);
            Assert.AreEqual(SensitivityAvailability.Available, s28.availability);
            Assert.IsTrue(s28.countsAvailable);
            Assert.IsTrue(s28.scenariosComputed);
            Assert.IsTrue(s28.official.evaluated);

            // 2. Exactly 27 measured (14/13, 5 losses) -> counts only, no scenarios
            var run27 = BuildClosedRun(
                Flick,
                liveUnits: Enumerable.Repeat(12, 14).ToArray(),
                stableUnits: Enumerable.Repeat(0, 13).ToArray(),
                liveLosses: new[] { StudyOutcome.Interrupted, StudyOutcome.OutsideWindow },
                stableLosses: new[] { StudyOutcome.Incomplete, StudyOutcome.Settings, StudyOutcome.OtherTraining });
            var s27 = IndividualSensitivity.Analyze(run27);
            AssertNoNaNOrInfinity(s27);
            Assert.AreEqual(SensitivityAvailability.InsufficientSample, s27.availability);
            Assert.IsTrue(s27.countsAvailable);
            Assert.IsFalse(s27.scenariosComputed);
            Assert.IsFalse(s27.official.evaluated);
            Assert.AreEqual(27, s27.totalCounts.measured);
            Assert.AreEqual(5, s27.totalCounts.missing);
            Assert.AreEqual(14, s27.liveCounts.measured);
            Assert.AreEqual(2, s27.liveCounts.missing);
            Assert.AreEqual(13, s27.stableCounts.measured);
            Assert.AreEqual(3, s27.stableCounts.missing);
            Assert.IsFalse(s27.hasObservedDifference);
            Assert.IsFalse(s27.hasBounds);
            Assert.IsFalse(s27.hasDeltaGrid);
            Assert.AreEqual(TippingStatus.NotAvailable, s27.belowPracticalMargin.status);
            Assert.AreEqual(TippingStatus.NotAvailable, s27.zeroOrReversal.status);
            Assert.IsNotEmpty(s27.unavailableReason);

            // 3. 28 measured but < 10 in one arm (9 Live, 19 Stable) -> counts only, no scenarios
            var runUnbalanced = BuildClosedRun(
                Track,
                liveUnits: Enumerable.Repeat(10, 9).ToArray(),
                stableUnits: Enumerable.Repeat(0, 19).ToArray(),
                liveLosses: new[] { StudyOutcome.Interrupted, StudyOutcome.OutsideWindow, StudyOutcome.Incomplete },
                stableLosses: new[] { StudyOutcome.Settings });
            var sUnbal = IndividualSensitivity.Analyze(runUnbalanced);
            AssertNoNaNOrInfinity(sUnbal);
            Assert.AreEqual(SensitivityAvailability.InsufficientSample, sUnbal.availability);
            Assert.IsTrue(sUnbal.countsAvailable);
            Assert.IsFalse(sUnbal.scenariosComputed);
            Assert.AreEqual(9, sUnbal.liveCounts.measured);
            Assert.AreEqual(19, sUnbal.stableCounts.measured);

            // 4. Extreme unbalanced valid closed run: 32 Live, 0 Stable -> zero NaN on missingProportion!
            var runZeroStable = BuildClosedRun(
                Track,
                liveUnits: Enumerable.Repeat(10, 32).ToArray(),
                stableUnits: Array.Empty<int>(),
                liveLosses: Array.Empty<StudyOutcome>(),
                stableLosses: Array.Empty<StudyOutcome>());
            var sZero = IndividualSensitivity.Analyze(runZeroStable);
            AssertNoNaNOrInfinity(sZero);
            Assert.AreEqual(SensitivityAvailability.InsufficientSample, sZero.availability);
            Assert.IsTrue(sZero.countsAvailable);
            Assert.IsFalse(sZero.scenariosComputed);
            Assert.AreEqual(0, sZero.stableCounts.drawn);
            Assert.IsFalse(sZero.stableCounts.hasMissingProportion);
            Assert.AreEqual(0.0, sZero.stableCounts.missingProportion, 1e-12);
        }

        [Test]
        public void AllStudyOutcomeLossReasons_CountedAccuratelyAndOnce()
        {
            var allLosses = new[]
            {
                StudyOutcome.Interrupted,
                StudyOutcome.OutsideWindow,
                StudyOutcome.Settings,
                StudyOutcome.InvalidOpening,
                StudyOutcome.OtherTraining,
                StudyOutcome.Stopped,
                StudyOutcome.Expired,
                StudyOutcome.Incomplete
            };

            var run = BuildClosedRun(
                Track,
                liveUnits: Enumerable.Repeat(4, 12).ToArray(),
                stableUnits: Enumerable.Repeat(0, 12).ToArray(),
                liveLosses: allLosses.Take(4).ToArray(),
                stableLosses: allLosses.Skip(4).ToArray());

            var sens = IndividualSensitivity.Analyze(run);
            Assert.AreEqual(SensitivityAvailability.InsufficientSample, sens.availability);
            Assert.IsTrue(sens.countsAvailable);

            Assert.AreEqual(32, sens.totalCounts.drawn);
            Assert.AreEqual(24, sens.totalCounts.measured);
            Assert.AreEqual(8, sens.totalCounts.missing);
            Assert.AreEqual(1, sens.totalCounts.interrupted);
            Assert.AreEqual(1, sens.totalCounts.outsideWindow);
            Assert.AreEqual(1, sens.totalCounts.settings);
            Assert.AreEqual(1, sens.totalCounts.invalidOpening);
            Assert.AreEqual(1, sens.totalCounts.otherTraining);
            Assert.AreEqual(1, sens.totalCounts.stopped);
            Assert.AreEqual(1, sens.totalCounts.expired);
            Assert.AreEqual(1, sens.totalCounts.incomplete);

            int liveSum = sens.liveCounts.interrupted + sens.liveCounts.outsideWindow +
                          sens.liveCounts.settings + sens.liveCounts.invalidOpening +
                          sens.liveCounts.otherTraining + sens.liveCounts.stopped +
                          sens.liveCounts.expired + sens.liveCounts.incomplete;
            int stableSum = sens.stableCounts.interrupted + sens.stableCounts.outsideWindow +
                            sens.stableCounts.settings + sens.stableCounts.invalidOpening +
                            sens.stableCounts.otherTraining + sens.stableCounts.stopped +
                            sens.stableCounts.expired + sens.stableCounts.incomplete;
            Assert.AreEqual(sens.liveCounts.missing, liveSum);
            Assert.AreEqual(sens.stableCounts.missing, stableSum);
            Assert.AreEqual(sens.liveCounts.drawn, sens.liveCounts.measured + sens.liveCounts.missing);
            Assert.AreEqual(sens.stableCounts.drawn, sens.stableCounts.measured + sens.stableCounts.missing);
        }

        [TestCase("nullRun", SensitivityAvailability.CorruptedData)]
        [TestCase("nullDays", SensitivityAvailability.CorruptedData)]
        [TestCase("active", SensitivityAvailability.ActiveStudy)]
        [TestCase("stopped", SensitivityAvailability.NotClosedNormally)]
        [TestCase("expired", SensitivityAvailability.NotClosedNormally)]
        [TestCase("unknownStatus", SensitivityAvailability.CorruptedData)]
        [TestCase("oldVersion", SensitivityAvailability.IncompatibleProtocol)]
        [TestCase("oldProtocol", SensitivityAvailability.IncompatibleProtocol)]
        [TestCase("wrongSkill", SensitivityAvailability.IncompatibleProtocol)]
        [TestCase("draws31", SensitivityAvailability.IncompleteDraws)]
        [TestCase("draws33", SensitivityAvailability.IncompleteDraws)]
        [TestCase("nullDay", SensitivityAvailability.CorruptedData)]
        [TestCase("badVisit", SensitivityAvailability.CorruptedData)]
        [TestCase("badPhase", SensitivityAvailability.CorruptedData)]
        [TestCase("armNone", SensitivityAvailability.CorruptedData)]
        [TestCase("unknownArm", SensitivityAvailability.CorruptedData)]
        [TestCase("pendingStarted", SensitivityAvailability.CorruptedData)]
        [TestCase("pendingAwaiting", SensitivityAvailability.CorruptedData)]
        [TestCase("unknownOutcome", SensitivityAvailability.CorruptedData)]
        [TestCase("nanBaseline", SensitivityAvailability.CorruptedData)]
        [TestCase("infFollow", SensitivityAvailability.CorruptedData)]
        [TestCase("badWindow", SensitivityAvailability.CorruptedData)]
        [TestCase("stableChanged", SensitivityAvailability.CorruptedData)]
        public void InvalidAndCorruptedStudies_RefusedCleanlyWithoutExceptionsOrNaN(string mode, SensitivityAvailability expected)
        {
            IndividualRun run = mode == "nullRun" ? null : BuildClosedRun(
                Track,
                liveUnits: Enumerable.Repeat(10, 15).ToArray(),
                stableUnits: Enumerable.Repeat(0, 15).ToArray(),
                liveLosses: new[] { StudyOutcome.Interrupted },
                stableLosses: new[] { StudyOutcome.OutsideWindow });

            switch (mode)
            {
                case "nullRun": break;
                case "nullDays": run.days = null; break;
                case "active": run.status = StudyStatus.Active; break;
                case "stopped": run.status = StudyStatus.Stopped; break;
                case "expired": run.status = StudyStatus.Expired; break;
                case "unknownStatus": run.status = (StudyStatus)77; break;
                case "oldVersion": run.version = 1; break;
                case "oldProtocol": run.protocol = AdaptiveCoach.Protocol - 1; break;
                case "wrongSkill": run.target = SkillId.VAL_REVEAL; break;
                case "draws31": run.days.RemoveAt(31); break;
                case "draws33": run.days.Add(MakeMeasuredDay(Track, 32, StudyArm.Live, 10)); break;
                case "nullDay": run.days[5] = null; break;
                case "badVisit": run.days[5].visit = run.days[4].visit; break;
                case "badPhase": run.days[5].phase = 4; break;
                case "armNone": run.days[5].arm = StudyArm.None; break;
                case "unknownArm": run.days[5].arm = (StudyArm)99; break;
                case "pendingStarted": run.days[31].outcome = StudyOutcome.Started; break;
                case "pendingAwaiting": run.days[31].outcome = StudyOutcome.Awaiting; break;
                case "unknownOutcome": run.days[31].outcome = (StudyOutcome)123; break;
                case "nanBaseline": run.days[0].baseline = float.NaN; break;
                case "infFollow": run.days[0].follow = float.PositiveInfinity; break;
                case "badWindow": run.days[0].returnTicks = run.days[0].closeTicks + TimeSpan.FromHours(10).Ticks; break;
                case "stableChanged":
                    var stableMeasured = run.days.First(d => d.arm == StudyArm.Stable && d.outcome == StudyOutcome.Measured);
                    stableMeasured.changes = 1;
                    break;
            }

            var sens = IndividualSensitivity.Analyze(run);
            AssertNoNaNOrInfinity(sens);
            Assert.AreEqual(expected, sens.availability);
            Assert.IsFalse(sens.countsAvailable, "Must not reveal counts for invalid/active/non-closed run: " + mode);
            Assert.IsFalse(sens.scenariosComputed);
            Assert.IsFalse(sens.hasObservedDifference);
            Assert.IsFalse(sens.hasBounds);
            Assert.IsFalse(sens.hasDeltaGrid);
            Assert.IsEmpty(sens.deltaGrid);
            Assert.AreEqual(TippingStatus.NotAvailable, sens.belowPracticalMargin.status);
            Assert.AreEqual(TippingStatus.NotAvailable, sens.zeroOrReversal.status);
            Assert.IsNotEmpty(sens.unavailableReason);
        }

        [Test]
        public void FlickAccuracyVetoAndHalfDivergence_ComputeScenariosAndPreserveOfficialVeto()
        {
            // 1. Flick accuracy veto: Live is much faster (+12% sym), but loses 5% first-click accuracy
            var vetoRun = BuildClosedRun(
                Flick,
                liveUnits: Enumerable.Repeat(24, 15).ToArray(),
                stableUnits: Enumerable.Repeat(0, 15).ToArray(),
                liveLosses: new[] { StudyOutcome.Interrupted },
                stableLosses: new[] { StudyOutcome.OutsideWindow },
                liveFollowAcc: 0.74f,
                stableFollowAcc: 0.80f);

            var vetoOfficial = IndividualAnalysis.Describe(vetoRun);
            Assert.IsTrue(vetoOfficial.evaluated);
            Assert.AreEqual(StudyArm.None, vetoOfficial.favored);
            Assert.AreEqual("A condição mais rápida também perdeu precisão.", vetoOfficial.reason);

            var vetoSens = IndividualSensitivity.Analyze(vetoRun, vetoOfficial);
            AssertNoNaNOrInfinity(vetoSens);
            Assert.AreEqual(SensitivityAvailability.Available, vetoSens.availability);
            Assert.IsTrue(vetoSens.scenariosComputed);
            Assert.AreEqual(StudyArm.None, vetoSens.official.favored);
            Assert.AreEqual(vetoOfficial.reason, vetoSens.official.reason);
            Assert.IsTrue(vetoSens.isFlickPrimaryOnlyCaveat);
            Assert.IsTrue(vetoSens.caveats.Any(c => c.Contains("precisão") && c.Contains("desfecho primário")));
            Assert.IsTrue(vetoSens.caveats.Any(c => c.Contains("inconclusivo")));

            // 2. Half divergence: first half favors Live (+20), second half favors Stable (-8), overall positive
            var divRun = BuildClosedRun(
                Track,
                liveUnits: Enumerable.Repeat(20, 8).Concat(Enumerable.Repeat(-6, 7)).ToArray(),
                stableUnits: Enumerable.Repeat(0, 15).ToArray(),
                liveLosses: new[] { StudyOutcome.Interrupted },
                stableLosses: new[] { StudyOutcome.OutsideWindow });

            var divOfficial = IndividualAnalysis.Describe(divRun);
            Assert.IsTrue(divOfficial.evaluated);
            Assert.AreEqual(StudyArm.None, divOfficial.favored);
            Assert.AreEqual("As duas metades não sustentam a mesma conclusão.", divOfficial.reason);

            var divSens = IndividualSensitivity.Analyze(divRun, divOfficial);
            AssertNoNaNOrInfinity(divSens);
            Assert.AreEqual(SensitivityAvailability.Available, divSens.availability);
            Assert.IsTrue(divSens.scenariosComputed);
            Assert.AreEqual(StudyArm.None, divSens.official.favored);
            Assert.AreEqual(divOfficial.reason, divSens.official.reason);
        }

        [Test]
        public void SensitivityAnalysis_DoesNotMutateProfileRunOrOfficialDecision()
        {
            var profile = MakeProfile(Flick);
            var run = BuildClosedRun(
                Flick,
                liveUnits: Enumerable.Repeat(16, 15).ToArray(),
                stableUnits: Enumerable.Repeat(0, 15).ToArray(),
                liveLosses: new[] { StudyOutcome.Interrupted },
                stableLosses: new[] { StudyOutcome.OutsideWindow });
            profile.individualRuns[0] = run;

            string profileBefore = JsonUtility.ToJson(profile, true);
            var officialBefore = IndividualAnalysis.Describe(run);

            var sens = IndividualSensitivity.Analyze(run);
            Assert.IsTrue(sens.scenariosComputed);

            string profileAfter = JsonUtility.ToJson(profile, true);
            var officialAfter = IndividualAnalysis.Describe(run);

            Assert.AreEqual(profileBefore, profileAfter, "Profile and IndividualRun must remain byte-for-byte unchanged.");
            Assert.AreEqual(officialBefore.evaluated, officialAfter.evaluated);
            Assert.AreEqual(officialBefore.favored, officialAfter.favored);
            Assert.AreEqual(officialBefore.reason, officialAfter.reason);
            Assert.AreEqual(officialBefore.pBound, officialAfter.pBound, 1e-15);
            Assert.AreEqual(officialBefore.worstMargin, officialAfter.worstMargin, 1e-15);
            Assert.AreEqual(officialBefore.difference, officialAfter.difference, 1e-15);
        }

        [Test]
        public void ExportStudy_PreservesOriginalJson_WritesSensitivity_HandlesPartialFailure_NoRealUserData()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "KinesisSensTest_" + Guid.NewGuid().ToString("N"));
            try
            {
                var repo = new ProfileRepository(tempDir);

                // 1. Active study: writes nothing
                var activeProfile = MakeProfile(Track);
                string activeMsg = repo.ExportStudy(activeProfile);
                Assert.AreEqual("Finalize o estudo antes de exportar.", activeMsg);
                Assert.IsEmpty(Directory.GetFiles(tempDir, "estudo_*.json"));
                Assert.IsEmpty(Directory.GetFiles(tempDir, "sensibilidade_*.json"));

                // 2. Closed compatible evaluated study: writes original estudo_<start>.json intact + sensibilidade_<start>.json
                var closedProfile = MakeProfile(Flick);
                var closedRun = BuildClosedRun(
                    Flick,
                    liveUnits: Enumerable.Repeat(18, 15).ToArray(),
                    stableUnits: Enumerable.Repeat(0, 15).ToArray(),
                    liveLosses: new[] { StudyOutcome.Interrupted },
                    stableLosses: new[] { StudyOutcome.OutsideWindow });
                closedRun.start = Epoch.AddDays(10).Ticks;
                closedProfile.individualRuns[0] = closedRun;

                string expectedOriginalJson = JsonUtility.ToJson(closedRun, true);
                var exportOk = repo.ExportStudyDetailed(closedProfile);
                Assert.IsTrue(exportOk.studyWritten);
                Assert.IsTrue(exportOk.sensitivityAttempted);
                Assert.IsTrue(exportOk.sensitivityWritten);
                Assert.IsFalse(exportOk.partialFailure);

                string origPath = Path.Combine(tempDir, "estudo_" + closedRun.start + ".json");
                string sensPath = Path.Combine(tempDir, "sensibilidade_" + closedRun.start + ".json");
                Assert.IsTrue(File.Exists(origPath));
                Assert.IsTrue(File.Exists(sensPath));
                Assert.AreEqual(expectedOriginalJson, File.ReadAllText(origPath),
                    "Original estudo_<start>.json must be preserved byte-for-byte.");

                string sensJson = File.ReadAllText(sensPath);
                Assert.IsFalse(sensJson.Contains("NaN"));
                Assert.IsFalse(sensJson.Contains("Infinity"));
                Assert.IsFalse(sensJson.Contains(tempDir), "Must not leak local file paths.");
                if (!string.IsNullOrEmpty(Environment.MachineName) && Environment.MachineName.Length > 3)
                    Assert.IsFalse(sensJson.Contains(Environment.MachineName), "Must not leak machine identifier.");

                var roundTrip = JsonUtility.FromJson<IndividualSensitivityReport>(sensJson);
                Assert.IsNotNull(roundTrip);
                Assert.AreEqual(SensitivityAvailability.Available, roundTrip.availability);
                Assert.AreEqual("Available", roundTrip.availabilityCode);
                Assert.IsTrue(roundTrip.scenariosComputed);
                Assert.AreEqual(81, roundTrip.deltaGrid.Count);
                Assert.AreEqual(9.0, roundTrip.observedDifference, 1e-12);
                Assert.IsTrue(roundTrip.isFlickPrimaryOnlyCaveat);

                // 3. Closed compatible study with insufficient sample (27 returns): writes both with explicit unavailable state
                var insuffProfile = MakeProfile(Track);
                var insuffRun = BuildClosedRun(
                    Track,
                    liveUnits: Enumerable.Repeat(10, 14).ToArray(),
                    stableUnits: Enumerable.Repeat(0, 13).ToArray(),
                    liveLosses: new[] { StudyOutcome.Interrupted, StudyOutcome.OutsideWindow },
                    stableLosses: new[] { StudyOutcome.Incomplete, StudyOutcome.Settings, StudyOutcome.OtherTraining });
                insuffRun.start = Epoch.AddDays(20).Ticks;
                insuffProfile.individualRuns[0] = insuffRun;

                var exportInsuff = repo.ExportStudyDetailed(insuffProfile);
                Assert.IsTrue(exportInsuff.studyWritten);
                Assert.IsTrue(exportInsuff.sensitivityWritten);
                var insuffRoundTrip = JsonUtility.FromJson<IndividualSensitivityReport>(
                    File.ReadAllText(Path.Combine(tempDir, "sensibilidade_" + insuffRun.start + ".json")));
                Assert.AreEqual(SensitivityAvailability.InsufficientSample, insuffRoundTrip.availability);
                Assert.IsTrue(insuffRoundTrip.countsAvailable);
                Assert.IsFalse(insuffRoundTrip.scenariosComputed);
                Assert.AreEqual(27, insuffRoundTrip.totalCounts.measured);
                Assert.AreEqual("NotAvailable", insuffRoundTrip.belowPracticalMargin.statusCode);

                // 4. Stopped study: writes ONLY original estudo_<start>.json, NO sensibilidade_<start>.json
                var stoppedProfile = MakeProfile(Track);
                var stoppedRun = IndividualStudy.Latest(stoppedProfile);
                stoppedRun.start = Epoch.AddDays(30).Ticks;
                IndividualStudy.Interrupt(stoppedProfile, Epoch.AddDays(31), StudyOutcome.Stopped);

                var exportStopped = repo.ExportStudyDetailed(stoppedProfile);
                Assert.IsTrue(exportStopped.studyWritten);
                Assert.IsFalse(exportStopped.sensitivityAttempted);
                Assert.IsFalse(exportStopped.sensitivityWritten);
                Assert.IsTrue(File.Exists(Path.Combine(tempDir, "estudo_" + stoppedRun.start + ".json")));
                Assert.IsFalse(File.Exists(Path.Combine(tempDir, "sensibilidade_" + stoppedRun.start + ".json")));

                // 5. Partial export failure: block sensibilidade_<start>.json with a directory
                var partialProfile = MakeProfile(Track);
                var partialRun = BuildClosedRun(
                    Track,
                    liveUnits: Enumerable.Repeat(10, 15).ToArray(),
                    stableUnits: Enumerable.Repeat(0, 15).ToArray(),
                    liveLosses: new[] { StudyOutcome.Interrupted },
                    stableLosses: new[] { StudyOutcome.OutsideWindow });
                partialRun.start = Epoch.AddDays(40).Ticks;
                partialProfile.individualRuns[0] = partialRun;

                string blockedSensPath = Path.Combine(tempDir, "sensibilidade_" + partialRun.start + ".json");
                Directory.CreateDirectory(blockedSensPath);

                var partialResult = repo.ExportStudyDetailed(partialProfile);
                Assert.IsTrue(partialResult.studyWritten, "Original study JSON must still be saved.");
                Assert.IsTrue(partialResult.sensitivityAttempted);
                Assert.IsFalse(partialResult.sensitivityWritten);
                Assert.IsTrue(partialResult.partialFailure);
                Assert.IsTrue(File.Exists(Path.Combine(tempDir, "estudo_" + partialRun.start + ".json")));
                Assert.AreEqual(JsonUtility.ToJson(partialRun, true),
                    File.ReadAllText(Path.Combine(tempDir, "estudo_" + partialRun.start + ".json")));
                Assert.IsFalse(File.Exists(blockedSensPath + ".tmp"), "Failed AtomicWrite must clean up .tmp file.");
                Assert.IsTrue(partialResult.message.Contains("estudo_" + partialRun.start + ".json"));
                Assert.IsTrue(partialResult.message.Contains("falhou") || partialResult.message.Contains("sem permissão"));
            }
            finally
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, true);
            }
        }

        [Test]
        public void UiFormatters_ProduceConcisePortugueseWithoutNaN()
        {
            var trackRun = BuildClosedRun(
                Track,
                liveUnits: Enumerable.Repeat(10, 15).ToArray(),
                stableUnits: Enumerable.Repeat(0, 15).ToArray(),
                liveLosses: new[] { StudyOutcome.Interrupted },
                stableLosses: new[] { StudyOutcome.OutsideWindow });
            var trackSens = IndividualSensitivity.Analyze(trackRun);
            string trackSummary = IndividualSensitivity.FormatUiSummaryPt(trackSens, Track);
            string trackCaveat = IndividualSensitivity.FormatUiCaveatPt(trackSens);
            Assert.IsFalse(trackSummary.Contains("NaN"));
            Assert.IsTrue(trackSummary.Contains("16,5"));
            Assert.IsTrue(trackSummary.Contains("sem inversão possível"));
            Assert.IsTrue(trackCaveat.Contains("limites matemáticos"));
            Assert.IsFalse(trackCaveat.Contains("flick"));

            var flickRun = BuildClosedRun(
                Flick,
                liveUnits: Enumerable.Repeat(10, 15).ToArray(),
                stableUnits: Enumerable.Repeat(0, 15).ToArray(),
                liveLosses: new[] { StudyOutcome.Interrupted },
                stableLosses: new[] { StudyOutcome.OutsideWindow });
            var flickSens = IndividualSensitivity.Analyze(flickRun);
            string flickCaveat = IndividualSensitivity.FormatUiCaveatPt(flickSens);
            Assert.IsTrue(flickCaveat.Contains("precisão"));
            Assert.IsTrue(flickCaveat.Contains("desfecho primário"));

            // Active study returns unavailable summary without exposing arm metrics
            var activeProfile = MakeProfile(Flick);
            var activeSens = IndividualSensitivity.Analyze(IndividualStudy.Latest(activeProfile));
            string activeSummary = IndividualSensitivity.FormatUiSummaryPt(activeSens, Flick);
            Assert.IsTrue(activeSummary.Contains("indisponível"));
            Assert.AreEqual("", IndividualSensitivity.FormatUiCaveatPt(activeSens));
        }
    }
}
