using System;
using System.Collections.Generic;
using System.Globalization;

namespace Kinesis.Core
{
    public enum SensitivityAvailability
    {
        Available,
        ActiveStudy,
        NotClosedNormally,
        IncompatibleProtocol,
        IncompleteDraws,
        CorruptedData,
        InsufficientSample
    }

    public enum TippingStatus
    {
        NotAvailable,
        NoMissingData,
        InitialTie,
        AlreadyBelowAtOrigin,
        Reached,
        Unreachable
    }

    [Serializable]
    public sealed class ArmOutcomeCounts
    {
        public bool available;
        public string arm = "";
        public int drawn;
        public int measured;
        public int missing;
        public bool hasMissingProportion;
        public double missingProportion;
        public int interrupted;
        public int outsideWindow;
        public int settings;
        public int invalidOpening;
        public int otherTraining;
        public int stopped;
        public int expired;
        public int incomplete;

        public static ArmOutcomeCounts Unavailable(string armName) => new ArmOutcomeCounts
        {
            available = false,
            arm = armName
        };

        public static ArmOutcomeCounts Empty(string armName) => new ArmOutcomeCounts
        {
            available = true,
            arm = armName
        };

        public void FinalizeProportion()
        {
            if (drawn > 0)
            {
                hasMissingProportion = true;
                missingProportion = (double)missing / drawn;
            }
            else
            {
                hasMissingProportion = false;
                missingProportion = 0.0;
            }
        }
    }

    [Serializable]
    public sealed class SensitivityScenarioPoint
    {
        public bool available;
        public string state = "unavailable";
        public string label = "";
        public bool hasDelta;
        public double delta;
        public double assumedLiveMissingMean;
        public double assumedStableMissingMean;
        public double completeLiveMean;
        public double completeStableMean;
        public double signedDifference;
        public bool hasAlignedAdvantage;
        public double alignedAdvantage;

        public static SensitivityScenarioPoint Unavailable(string pointLabel) => new SensitivityScenarioPoint
        {
            available = false,
            state = "unavailable",
            label = pointLabel
        };
    }

    [Serializable]
    public sealed class TippingThresholdResult
    {
        public string thresholdName = "";
        public double thresholdValue;
        public TippingStatus status = TippingStatus.NotAvailable;
        public string statusCode = "NotAvailable";
        public bool hasDelta;
        public double delta;
        public bool hasAdvantageAtDelta;
        public double advantageAtDelta;
        public string note = "";

        public static TippingThresholdResult Create(
            string name,
            double value,
            TippingStatus tippingStatus,
            string noteText,
            bool hasDeltaValue = false,
            double deltaValue = 0.0,
            bool hasAdvantageValue = false,
            double advantageValue = 0.0) => new TippingThresholdResult
        {
            thresholdName = name,
            thresholdValue = value,
            status = tippingStatus,
            statusCode = tippingStatus.ToString(),
            hasDelta = hasDeltaValue,
            delta = hasDeltaValue ? deltaValue : 0.0,
            hasAdvantageAtDelta = hasAdvantageValue,
            advantageAtDelta = hasAdvantageValue ? advantageValue : 0.0,
            note = noteText
        };
    }

    [Serializable]
    public sealed class OfficialDecisionSnapshot
    {
        public bool available;
        public bool evaluated;
        public StudyArm favored;
        public string favoredCode = "None";
        public string reason = "";
        public int measured;
        public int liveMeasured;
        public int stableMeasured;
        public int missing;
        public int liveChanged;
        public double difference;
        public double liveMean;
        public double stableMean;
        public double worstMargin;
        public double pBound = 1.0;
        public double accuracyDifference;

        public static OfficialDecisionSnapshot Unavailable(string fallbackReason) => new OfficialDecisionSnapshot
        {
            available = false,
            evaluated = false,
            favored = StudyArm.None,
            favoredCode = StudyArm.None.ToString(),
            reason = fallbackReason ?? "",
            pBound = 1.0
        };

        public static OfficialDecisionSnapshot From(IndividualResult result)
        {
            if (result == null) return Unavailable("");
            return new OfficialDecisionSnapshot
            {
                available = true,
                evaluated = result.evaluated,
                favored = result.favored,
                favoredCode = result.favored.ToString(),
                reason = result.reason ?? "",
                measured = result.measured,
                liveMeasured = result.live,
                stableMeasured = result.stable,
                missing = result.missing,
                liveChanged = result.changed,
                difference = result.difference,
                liveMean = result.liveMean,
                stableMean = result.stableMean,
                worstMargin = result.worstMargin,
                pBound = result.pBound,
                accuracyDifference = result.accuracyDifference
            };
        }
    }

    [Serializable]
    public sealed class IndividualSensitivityReport
    {
        public int schemaVersion = 1;
        public int studyVersion;
        public int coachProtocol;
        public long studyStartTicks;
        public string targetSkill = "";
        public string outcomeUnit = "";
        public double scoreBound;
        public double deltaStep;
        public double deltaMax;
        public double practicalMargin;

        public SensitivityAvailability availability = SensitivityAvailability.CorruptedData;
        public string availabilityCode = "CorruptedData";
        public string unavailableReason = "";
        public bool countsAvailable;
        public bool scenariosComputed;

        public OfficialDecisionSnapshot official = OfficialDecisionSnapshot.Unavailable("");

        public ArmOutcomeCounts liveCounts = ArmOutcomeCounts.Unavailable("Live");
        public ArmOutcomeCounts stableCounts = ArmOutcomeCounts.Unavailable("Stable");
        public ArmOutcomeCounts totalCounts = ArmOutcomeCounts.Unavailable("Total");

        public bool hasObservedDifference;
        public double liveObservedSum;
        public double stableObservedSum;
        public double liveObservedMean;
        public double stableObservedMean;
        public double observedDifference;
        public bool isInitialTie;
        public int observedSign;
        public string observedDirectionCode = "Unavailable";

        public bool hasBounds;
        public SensitivityScenarioPoint referenceScenario = SensitivityScenarioPoint.Unavailable("observed_reference");
        public SensitivityScenarioPoint lowerExtreme = SensitivityScenarioPoint.Unavailable("lower_extreme");
        public SensitivityScenarioPoint upperExtreme = SensitivityScenarioPoint.Unavailable("upper_extreme");
        public double extremeLowerBound;
        public double extremeUpperBound;
        public bool worstMarginMatchesExtreme;

        public bool hasDeltaGrid;
        public SensitivityScenarioPoint atOrigin = SensitivityScenarioPoint.Unavailable("delta_origin");
        public SensitivityScenarioPoint atPracticalMargin = SensitivityScenarioPoint.Unavailable("delta_practical_margin");
        public SensitivityScenarioPoint atMaxDelta = SensitivityScenarioPoint.Unavailable("delta_max");
        public List<SensitivityScenarioPoint> deltaGrid = new List<SensitivityScenarioPoint>();

        public TippingThresholdResult belowPracticalMargin = TippingThresholdResult.Create(
            "below_practical_margin", 0.0, TippingStatus.NotAvailable, "Análise indisponível.");
        public TippingThresholdResult zeroOrReversal = TippingThresholdResult.Create(
            "zero_or_reversal", 0.0, TippingStatus.NotAvailable, "Análise indisponível.");

        public bool isFlickPrimaryOnlyCaveat;
        public List<string> caveats = new List<string>();
    }

    // Deterministic sensitivity analysis for missing returns in closed individual studies.
    // Separate from the official IndividualAnalysis.Describe decision; never mutates inputs
    // and never re-runs randomization tests per scenario.
    public static class IndividualSensitivity
    {
        public const double UnitStep = 0.5;
        public const double ScoreBound = UnitStep * IndividualAnalysis.Bound; // 20.0
        public const double DeltaMax = 2.0 * ScoreBound; // 40.0
        public const int GridSteps = 2 * IndividualAnalysis.Bound; // 80 steps -> 81 points (0.0 to 40.0)
        public const double FlickPracticalMargin = 4.0;
        public const double TrackingPracticalMargin = 3.0;

        private static CultureInfo PtBr => CultureInfo.GetCultureInfo("pt-BR");

        public static double PracticalMargin(SkillId target) =>
            target == SkillId.VAL_FLICK_CONFIRM ? FlickPracticalMargin :
            target == SkillId.OW_REACTIVE_STRAFE ? TrackingPracticalMargin : 0.0;

        public static string OutcomeUnitPt(SkillId target) =>
            target == SkillId.VAL_FLICK_CONFIRM ? "pontos de variação percentual simétrica" :
            target == SkillId.OW_REACTIVE_STRAFE ? "pontos percentuais de contato" : "";

        public static string ShortOutcomeUnitPt(SkillId target) =>
            target == SkillId.VAL_FLICK_CONFIRM ? "% simétrico" :
            target == SkillId.OW_REACTIVE_STRAFE ? "p.p." : "";

        private static string TargetSkillCode(SkillId target) =>
            target == SkillId.VAL_FLICK_CONFIRM ? "VAL_FLICK_CONFIRM" :
            target == SkillId.OW_REACTIVE_STRAFE ? "OW_REACTIVE_STRAFE" : "UNSUPPORTED";

        private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        private static bool IsKnownOutcome(StudyOutcome outcome)
        {
            switch (outcome)
            {
                case StudyOutcome.Started:
                case StudyOutcome.Awaiting:
                case StudyOutcome.Measured:
                case StudyOutcome.Interrupted:
                case StudyOutcome.OutsideWindow:
                case StudyOutcome.Settings:
                case StudyOutcome.InvalidOpening:
                case StudyOutcome.OtherTraining:
                case StudyOutcome.Stopped:
                case StudyOutcome.Expired:
                case StudyOutcome.Incomplete:
                    return true;
                default:
                    return false;
            }
        }

        private static void RecordLossOutcome(ArmOutcomeCounts armCounts, ArmOutcomeCounts totalCounts, StudyOutcome outcome)
        {
            armCounts.missing++;
            totalCounts.missing++;
            switch (outcome)
            {
                case StudyOutcome.Interrupted:
                    armCounts.interrupted++;
                    totalCounts.interrupted++;
                    break;
                case StudyOutcome.OutsideWindow:
                    armCounts.outsideWindow++;
                    totalCounts.outsideWindow++;
                    break;
                case StudyOutcome.Settings:
                    armCounts.settings++;
                    totalCounts.settings++;
                    break;
                case StudyOutcome.InvalidOpening:
                    armCounts.invalidOpening++;
                    totalCounts.invalidOpening++;
                    break;
                case StudyOutcome.OtherTraining:
                    armCounts.otherTraining++;
                    totalCounts.otherTraining++;
                    break;
                case StudyOutcome.Stopped:
                    armCounts.stopped++;
                    totalCounts.stopped++;
                    break;
                case StudyOutcome.Expired:
                    armCounts.expired++;
                    totalCounts.expired++;
                    break;
                case StudyOutcome.Incomplete:
                    armCounts.incomplete++;
                    totalCounts.incomplete++;
                    break;
            }
        }

        private static IndividualSensitivityReport MakeUnavailable(
            IndividualRun run,
            SensitivityAvailability status,
            string reason)
        {
            bool supportedTarget = run != null &&
                (run.target == SkillId.VAL_FLICK_CONFIRM || run.target == SkillId.OW_REACTIVE_STRAFE);
            double margin = supportedTarget ? PracticalMargin(run.target) : 0.0;
            var report = new IndividualSensitivityReport
            {
                studyVersion = run?.version ?? 0,
                coachProtocol = run?.protocol ?? 0,
                studyStartTicks = run?.start ?? 0,
                targetSkill = supportedTarget ? TargetSkillCode(run.target) : "UNSUPPORTED",
                outcomeUnit = supportedTarget ? OutcomeUnitPt(run.target) : "",
                scoreBound = ScoreBound,
                deltaStep = UnitStep,
                deltaMax = DeltaMax,
                practicalMargin = margin,
                availability = status,
                availabilityCode = status.ToString(),
                unavailableReason = reason,
                countsAvailable = false,
                scenariosComputed = false,
                official = OfficialDecisionSnapshot.Unavailable(reason),
                isFlickPrimaryOnlyCaveat = supportedTarget && run.target == SkillId.VAL_FLICK_CONFIRM,
                belowPracticalMargin = TippingThresholdResult.Create(
                    "below_practical_margin", margin, TippingStatus.NotAvailable, reason),
                zeroOrReversal = TippingThresholdResult.Create(
                    "zero_or_reversal", 0.0, TippingStatus.NotAvailable, reason)
            };
            report.caveats.Add("A análise de sensibilidade não altera a decisão oficial de IndividualAnalysis.Describe.");
            if (status == SensitivityAvailability.ActiveStudy)
                report.caveats.Add("Resultados parciais não são exibidos durante a coleta.");
            return report;
        }

        // A decision passed separately has no run identity. Keep the original call
        // signature for existing consumers but never trust an unbound snapshot.
        public static IndividualSensitivityReport Analyze(IndividualRun run, IndividualResult official) => Analyze(run);

        public static IndividualSensitivityReport Analyze(IndividualRun run)
        {
            if (run == null || run.days == null)
                return MakeUnavailable(run, SensitivityAvailability.CorruptedData, "Sem estudo válido.");

            switch (run.status)
            {
                case StudyStatus.Active:
                    return MakeUnavailable(run, SensitivityAvailability.ActiveStudy,
                        "Coleta em andamento. A sensibilidade só fica disponível após o encerramento normal.");
                case StudyStatus.Stopped:
                    return MakeUnavailable(run, SensitivityAvailability.NotClosedNormally,
                        "Estudo interrompido antes da conclusão do protocolo.");
                case StudyStatus.Expired:
                    return MakeUnavailable(run, SensitivityAvailability.NotClosedNormally,
                        "Estudo expirado antes da conclusão do protocolo.");
                case StudyStatus.Closed:
                    break;
                default:
                    return MakeUnavailable(run, SensitivityAvailability.CorruptedData,
                        "Estado de estudo inválido ou desconhecido.");
            }

            if (run.version != IndividualStudy.Version ||
                run.protocol != AdaptiveCoach.Protocol ||
                (run.target != SkillId.VAL_FLICK_CONFIRM && run.target != SkillId.OW_REACTIVE_STRAFE))
            {
                return MakeUnavailable(run, SensitivityAvailability.IncompatibleProtocol,
                    "Protocolo, versão ou habilidade incompatível com a versão atual.");
            }

            if (run.days.Count != IndividualStudy.Limit)
            {
                return MakeUnavailable(run, SensitivityAvailability.IncompleteDraws,
                    "Coleta encerrada sem completar os 32 sorteios do protocolo.");
            }

            bool flick = run.target == SkillId.VAL_FLICK_CONFIRM;
            float maxPrimary = flick ? 100f : 1f;
            var liveCounts = ArmOutcomeCounts.Empty("Live");
            var stableCounts = ArmOutcomeCounts.Empty("Stable");
            var totalCounts = ArmOutcomeCounts.Empty("Total");

            long liveUnitSum = 0;
            long stableUnitSum = 0;
            int previousVisit = 0;

            for (int i = 0; i < run.days.Count; i++)
            {
                var d = run.days[i];
                if (d == null || d.visit <= previousVisit || d.session < 1 || d.phase != (d.session - 1) % 4)
                    return MakeUnavailable(run, SensitivityAvailability.CorruptedData, "Registro de sorteio inconsistente.");

                if (d.arm != StudyArm.Live && d.arm != StudyArm.Stable)
                    return MakeUnavailable(run, SensitivityAvailability.CorruptedData, "Condição sorteada inválida ou ausente.");

                if (!IsKnownOutcome(d.outcome))
                    return MakeUnavailable(run, SensitivityAvailability.CorruptedData, "Motivo de desfecho desconhecido.");

                if (d.outcome == StudyOutcome.Started || d.outcome == StudyOutcome.Awaiting)
                    return MakeUnavailable(run, SensitivityAvailability.CorruptedData, "Sorteio pendente em estudo encerrado.");

                // Every draw follows a valid opening, including draws without a return.
                // An interrupted draw may legitimately have no closing or return time.
                if (d.openTicks <= 0 || d.openTicks > DateTime.MaxValue.Ticks ||
                    d.closeTicks < 0 || d.closeTicks > DateTime.MaxValue.Ticks ||
                    d.returnTicks < 0 || d.returnTicks > DateTime.MaxValue.Ticks ||
                    d.changes < 0 || !IsFinite(d.baseline) || d.baseline < 0 || d.baseline > maxPrimary ||
                    !IsFinite(d.accuracy) || d.accuracy < 0 || d.accuracy > 1)
                    return MakeUnavailable(run, SensitivityAvailability.CorruptedData, "Dados de abertura ou de prática inválidos.");

                previousVisit = d.visit;
                var armCounts = d.arm == StudyArm.Live ? liveCounts : stableCounts;
                armCounts.drawn++;
                totalCounts.drawn++;

                if (d.outcome != StudyOutcome.Measured)
                {
                    RecordLossOutcome(armCounts, totalCounts, d.outcome);
                    continue;
                }

                if (!(IsFinite(d.follow) && IsFinite(d.followAccuracy) &&
                      IsFinite(d.practice) && IsFinite(d.planned) &&
                      d.openTicks < d.closeTicks && d.closeTicks < d.returnTicks &&
                      d.Hours >= 22.0 && d.Hours <= 72.0 &&
                      d.follow >= 0f && d.follow <= maxPrimary &&
                      d.followAccuracy >= 0f && d.followAccuracy <= 1f &&
                      d.practice >= 60f && Math.Abs(d.practice - d.planned) < 0.5f &&
                      (d.arm != StudyArm.Stable || d.changes == 0)))
                {
                    return MakeUnavailable(run, SensitivityAvailability.CorruptedData, "Medição fora do protocolo ou corrompida.");
                }

                int units = IndividualAnalysis.Units(run.target, d);
                if (units < -IndividualAnalysis.Bound || units > IndividualAnalysis.Bound)
                    return MakeUnavailable(run, SensitivityAvailability.CorruptedData, "Escore fora dos limites permitidos.");

                armCounts.measured++;
                totalCounts.measured++;
                if (d.arm == StudyArm.Live) liveUnitSum += units;
                else stableUnitSum += units;
            }

            liveCounts.FinalizeProportion();
            stableCounts.FinalizeProportion();
            totalCounts.FinalizeProportion();

            var officialReport = IndividualAnalysis.Describe(run);

            double margin = PracticalMargin(run.target);
            long marginInt = (long)margin;

            var report = new IndividualSensitivityReport
            {
                studyVersion = run.version,
                coachProtocol = run.protocol,
                studyStartTicks = run.start,
                targetSkill = TargetSkillCode(run.target),
                outcomeUnit = OutcomeUnitPt(run.target),
                scoreBound = ScoreBound,
                deltaStep = UnitStep,
                deltaMax = DeltaMax,
                practicalMargin = margin,
                countsAvailable = true,
                official = OfficialDecisionSnapshot.From(officialReport),
                liveCounts = liveCounts,
                stableCounts = stableCounts,
                totalCounts = totalCounts,
                isFlickPrimaryOnlyCaveat = flick
            };

            report.caveats.Add("Os motivos de perda registrados em StudyOutcome não provam que as ausências são aleatórias.");
            report.caveats.Add("A decisão oficial permanece exclusivamente a de IndividualAnalysis.Describe, inclusive quando inconclusiva ou vetada.");
            if (flick)
            {
                report.caveats.Add("Em flick, a precisão do primeiro clique dos retornos ausentes também é desconhecida; os cenários tratam apenas do desfecho primário.");
            }

            if (officialReport == null || !officialReport.evaluated)
            {
                string reason = string.IsNullOrEmpty(officialReport?.reason)
                    ? "Poucos retornos válidos ou sorteios desequilibrados."
                    : officialReport.reason;
                report.availability = SensitivityAvailability.InsufficientSample;
                report.availabilityCode = SensitivityAvailability.InsufficientSample.ToString();
                report.unavailableReason = reason;
                report.scenariosComputed = false;
                report.belowPracticalMargin = TippingThresholdResult.Create(
                    "below_practical_margin", margin, TippingStatus.NotAvailable, reason);
                report.zeroOrReversal = TippingThresholdResult.Create(
                    "zero_or_reversal", 0.0, TippingStatus.NotAvailable, reason);
                return report;
            }

            // officialReport.evaluated == true guarantees kL >= 10, kS >= 10, nL >= 10, nS >= 10.
            long nL = liveCounts.drawn;
            long mL = liveCounts.missing;
            long kL = liveCounts.measured;
            long nS = stableCounts.drawn;
            long mS = stableCounts.missing;
            long kS = stableCounts.measured;

            double sumL = UnitStep * liveUnitSum;
            double sumS = UnitStep * stableUnitSum;
            double meanL = sumL / kL;
            double meanS = sumS / kS;

            long diffCross = liveUnitSum * kS - stableUnitSum * kL;
            int sign = Math.Sign(diffCross);
            bool isTie = sign == 0;
            double observedDiff = isTie ? 0.0 : (meanL - meanS);

            report.availability = SensitivityAvailability.Available;
            report.availabilityCode = SensitivityAvailability.Available.ToString();
            report.unavailableReason = "";
            report.scenariosComputed = true;

            report.hasObservedDifference = true;
            report.liveObservedSum = sumL;
            report.stableObservedSum = sumS;
            report.liveObservedMean = meanL;
            report.stableObservedMean = meanS;
            report.observedDifference = observedDiff;
            report.isInitialTie = isTie;
            report.observedSign = sign;
            report.observedDirectionCode = sign > 0 ? "Live" : sign < 0 ? "Stable" : "Tie";

            // Reference scenario: x_a = u_a -> complete mean equals observed mean u_a
            double refCompleteL = (sumL + mL * meanL) / nL;
            double refCompleteS = (sumS + mS * meanS) / nS;
            double refDiff = isTie ? 0.0 : (refCompleteL - refCompleteS);
            report.referenceScenario = new SensitivityScenarioPoint
            {
                available = true,
                state = "available",
                label = "observed_reference",
                hasDelta = false,
                assumedLiveMissingMean = meanL,
                assumedStableMissingMean = meanS,
                completeLiveMean = refCompleteL,
                completeStableMean = refCompleteS,
                signedDifference = refDiff,
                hasAlignedAdvantage = !isTie,
                alignedAdvantage = isTie ? 0.0 : sign * refDiff
            };

            // Extreme mathematical bounds under bounded outcome [-20, +20] (0.5 * Bound)
            double lowCompleteL = (sumL + mL * (-ScoreBound)) / nL;
            double lowCompleteS = (sumS + mS * ScoreBound) / nS;
            double lowerBound = lowCompleteL - lowCompleteS;

            double highCompleteL = (sumL + mL * ScoreBound) / nL;
            double highCompleteS = (sumS + mS * (-ScoreBound)) / nS;
            double upperBound = highCompleteL - highCompleteS;

            report.lowerExtreme = new SensitivityScenarioPoint
            {
                available = true,
                state = "available",
                label = "lower_extreme",
                hasDelta = false,
                assumedLiveMissingMean = -ScoreBound,
                assumedStableMissingMean = ScoreBound,
                completeLiveMean = lowCompleteL,
                completeStableMean = lowCompleteS,
                signedDifference = lowerBound,
                hasAlignedAdvantage = !isTie,
                alignedAdvantage = isTie ? 0.0 : sign * lowerBound
            };

            report.upperExtreme = new SensitivityScenarioPoint
            {
                available = true,
                state = "available",
                label = "upper_extreme",
                hasDelta = false,
                assumedLiveMissingMean = ScoreBound,
                assumedStableMissingMean = -ScoreBound,
                completeLiveMean = highCompleteL,
                completeStableMean = highCompleteS,
                signedDifference = upperBound,
                hasAlignedAdvantage = !isTie,
                alignedAdvantage = isTie ? 0.0 : sign * upperBound
            };

            report.hasBounds = true;
            report.extremeLowerBound = lowerBound;
            report.extremeUpperBound = upperBound;

            double expectedWorst = sign >= 0 ? lowerBound : -upperBound;
            report.worstMarginMatchesExtreme = Math.Abs(expectedWorst - officialReport.worstMargin) <= 1e-12;

            report.caveats.Add("Os limites inferior e superior são limites matemáticos sob hipóteses extremas, sem probabilidade nem intervalo de confiança estatístico.");
            report.caveats.Add("Delta é um deslocamento hipotético por braço em unidades do desfecho (não um número de sessões) e avalia apenas a diferença média, não quando o teste de randomização passaria.");
            if (officialReport.favored == StudyArm.None)
                report.caveats.Add("Um resultado oficial inconclusivo não deve ser atribuído exclusivamente às perdas.");

            bool hasMissing = (mL + mS) > 0;
            if (isTie)
            {
                report.hasDeltaGrid = false;
                report.deltaGrid = new List<SensitivityScenarioPoint>();
                report.atOrigin = SensitivityScenarioPoint.Unavailable("delta_origin");
                report.atPracticalMargin = SensitivityScenarioPoint.Unavailable("delta_practical_margin");
                report.atMaxDelta = SensitivityScenarioPoint.Unavailable("delta_max");

                TippingStatus tieStatus = hasMissing ? TippingStatus.InitialTie : TippingStatus.NoMissingData;
                string tieNote = hasMissing
                    ? "Empate inicial (D = 0): nenhuma direção foi escolhida para varrer delta."
                    : "Ausência de perdas e empate inicial (D = 0): os limites coincidem com D e o ponto de mudança é inaplicável.";
                report.belowPracticalMargin = TippingThresholdResult.Create(
                    "below_practical_margin", margin, tieStatus, tieNote);
                report.zeroOrReversal = TippingThresholdResult.Create(
                    "zero_or_reversal", 0.0, tieStatus, tieNote);
                return report;
            }

            // D != 0: fix s = sign(D) once and sweep delta in [0, 40] step 0.5 using exact rational comparisons.
            report.hasDeltaGrid = true;
            report.deltaGrid = new List<SensitivityScenarioPoint>(GridSteps + 1);

            long maxClampL = IndividualAnalysis.Bound * kL;
            long maxClampS = IndividualAnalysis.Bound * kS;
            long qL = 2L * kL * nL;
            long qS = 2L * kS * nS;
            long diffDen = qL * qS;
            long marginThresholdNum = marginInt * diffDen;

            int marginStep = (int)(marginInt * 2L);
            int firstBelowMarginStep = -1;
            int firstZeroStep = -1;

            for (int step = 0; step <= GridSteps; step++)
            {
                double delta = UnitStep * step;

                long rawL = liveUnitSum - sign * kL * step;
                long clampedL = Math.Max(-maxClampL, Math.Min(maxClampL, rawL));
                long rawS = stableUnitSum + sign * kS * step;
                long clampedS = Math.Max(-maxClampS, Math.Min(maxClampS, rawS));

                double xL = (double)clampedL / (2L * kL);
                double xS = (double)clampedS / (2L * kS);

                long pL = kL * liveUnitSum + mL * clampedL;
                long pS = kS * stableUnitSum + mS * clampedS;

                double completeL = (double)pL / qL;
                double completeS = (double)pS / qS;

                long diffNum = pL * qS - pS * qL;
                long advNum = sign * diffNum;

                double signedDiff = diffNum == 0 ? 0.0 : (double)diffNum / diffDen;
                double alignedAdv = advNum == 0 ? 0.0 : (double)advNum / diffDen;

                var point = new SensitivityScenarioPoint
                {
                    available = true,
                    state = "available",
                    label = step == 0 ? "delta_origin" :
                            step == marginStep ? "delta_practical_margin" :
                            step == GridSteps ? "delta_max" : "delta_grid",
                    hasDelta = true,
                    delta = delta,
                    assumedLiveMissingMean = xL,
                    assumedStableMissingMean = xS,
                    completeLiveMean = completeL,
                    completeStableMean = completeS,
                    signedDifference = signedDiff,
                    hasAlignedAdvantage = true,
                    alignedAdvantage = alignedAdv
                };

                report.deltaGrid.Add(point);
                if (step == 0) report.atOrigin = point;
                if (step == marginStep) report.atPracticalMargin = point;
                if (step == GridSteps) report.atMaxDelta = point;

                if (hasMissing)
                {
                    if (firstBelowMarginStep < 0 && advNum < marginThresholdNum)
                        firstBelowMarginStep = step;
                    if (firstZeroStep < 0 && advNum <= 0L)
                        firstZeroStep = step;
                }
            }

            if (!hasMissing)
            {
                const string noLossNote = "Sem perdas: os limites coincidem com D e o ponto de mudança é inaplicável.";
                report.belowPracticalMargin = TippingThresholdResult.Create(
                    "below_practical_margin", margin, TippingStatus.NoMissingData, noLossNote);
                report.zeroOrReversal = TippingThresholdResult.Create(
                    "zero_or_reversal", 0.0, TippingStatus.NoMissingData, noLossNote);
                return report;
            }

            if (firstBelowMarginStep == 0)
            {
                report.belowPracticalMargin = TippingThresholdResult.Create(
                    "below_practical_margin",
                    margin,
                    TippingStatus.AlreadyBelowAtOrigin,
                    "A vantagem média observada já está abaixo da margem prática na origem (delta = 0).",
                    hasDeltaValue: true,
                    deltaValue: 0.0,
                    hasAdvantageValue: true,
                    advantageValue: report.deltaGrid[0].alignedAdvantage);
            }
            else if (firstBelowMarginStep > 0)
            {
                var pt = report.deltaGrid[firstBelowMarginStep];
                report.belowPracticalMargin = TippingThresholdResult.Create(
                    "below_practical_margin",
                    margin,
                    TippingStatus.Reached,
                    "Primeiro passo da grade em que a vantagem média cai estritamente abaixo da margem prática (não indica aprovação no teste estatístico).",
                    hasDeltaValue: true,
                    deltaValue: pt.delta,
                    hasAdvantageValue: true,
                    advantageValue: pt.alignedAdvantage);
            }
            else
            {
                report.belowPracticalMargin = TippingThresholdResult.Create(
                    "below_practical_margin",
                    margin,
                    TippingStatus.Unreachable,
                    "Mesmo no extremo permitido (delta = 40), a vantagem média permanece igual ou acima da margem prática.");
            }

            if (firstZeroStep >= 0)
            {
                var pt = report.deltaGrid[firstZeroStep];
                report.zeroOrReversal = TippingThresholdResult.Create(
                    "zero_or_reversal",
                    0.0,
                    TippingStatus.Reached,
                    "Primeiro passo da grade em que a vantagem média zera ou inverte (A <= 0; refere-se apenas à média).",
                    hasDeltaValue: true,
                    deltaValue: pt.delta,
                    hasAdvantageValue: true,
                    advantageValue: pt.alignedAdvantage);
            }
            else
            {
                report.zeroOrReversal = TippingThresholdResult.Create(
                    "zero_or_reversal",
                    0.0,
                    TippingStatus.Unreachable,
                    "Nenhuma inversão da vantagem média é possível dentro dos limites do escore (A(40) > 0).");
            }

            return report;
        }

        private static string FmtSigned(double v) => v.ToString("+0.00#;-0.00#;0.00", PtBr);
        private static string FmtDelta(double v) => v.ToString("0.0", PtBr);

        public static string FormatUiSummaryPt(IndividualSensitivityReport report, SkillId target)
        {
            if (report == null || !report.countsAvailable) return "Sensibilidade indisponível. " + report?.unavailableReason;
            string arms = $"Perdas ao vivo {report.liveCounts.missing}/{report.liveCounts.drawn}, estável {report.stableCounts.missing}/{report.stableCounts.drawn}";
            if (!report.scenariosComputed) return arms + " • Sem cenários por falta de retornos comparáveis.";
            string unit = ShortOutcomeUnitPt(target);
            if (report.totalCounts.missing == 0)
                return $"Sem perdas • Ao vivo menos estável {FmtSigned(report.observedDifference)} {unit}.";

            string bounds = $"Ao vivo menos estável de {FmtSigned(report.extremeLowerBound)} a {FmtSigned(report.extremeUpperBound)} {unit}";
            if (report.isInitialTie) return $"{arms} • Empate observado • {bounds}.";

            string marginPart = report.belowPracticalMargin.status == TippingStatus.AlreadyBelowAtOrigin
                ? "já abaixo da margem"
                : report.belowPracticalMargin.status == TippingStatus.Reached
                    ? $"abaixo da margem em Δ = {FmtDelta(report.belowPracticalMargin.delta)}"
                    : "margem mantida até Δ = 40";
            string zeroPart = "sem inversão possível";
            if (report.zeroOrReversal.status == TippingStatus.Reached)
            {
                string crossing = report.zeroOrReversal.advantageAtDelta < 0 ? "inversão" : "empate";
                zeroPart = $"{crossing} em Δ = {FmtDelta(report.zeroOrReversal.delta)}";
            }
            return $"{arms} • {bounds} • {marginPart} • {zeroPart}.";
        }

        public static string FormatUiCaveatPt(IndividualSensitivityReport report)
        {
            if (report == null || !report.scenariosComputed || report.totalCounts.missing == 0) return "";
            string text = "Os extremos são limites matemáticos e não indicam probabilidades.";
            if (!report.isInitialTie)
            {
                string unit = report.isFlickPrimaryOnlyCaveat ? "% simétrico" : "p.p.";
                text += $" Δ desloca a média dos ausentes em cada condição contra a vantagem observada. Margem de {report.practicalMargin:0} {unit}. A decisão permanece igual.";
            }
            if (report.isFlickPrimaryOnlyCaveat)
                text += " Os cenários cobrem só o desfecho primário. A precisão dos ausentes é desconhecida.";
            return text;
        }
    }
}
