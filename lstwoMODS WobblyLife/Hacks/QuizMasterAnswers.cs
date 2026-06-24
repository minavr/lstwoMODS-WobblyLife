using System;
using System.Reflection;
using System.Text;
using lstwoMODS_Core;
using lstwoMODS_Core.Hacks;
using lstwoMODS_Core.UI.TabMenus;
using UnityEngine;
using UnityEngine.UI;

namespace lstwoMODS_WobblyLife.Hacks;

/// <summary>
/// AzzaMods parity: "Quiz Master Answers".
///
/// Read-only cheat for the Quiz Master trivia job: it reveals the correct answer for the question
/// currently shown on the studio's TV, so the local player always knows which button to press.
///
/// HOW IT WORKS (no Harmony patch needed — pure per-frame read):
/// - The studio's <c>QuizMasterTV</c> (a HawkNetworkBehaviour Component; present in the 0.9.6.5
///   reference assembly at line 31691, and in live 1.0.0.3 at line 44373) holds the live question
///   state in three PRIVATE instance fields whose names are byte-identical in both builds:
///     * <c>int questionIndex</c>   — index of the question on screen; -1 when none is live.
///     * <c>int questionNum</c>     — the human "Question #n" counter.
///     * <c>QuizMasterQuestionsData questionsData</c> — the loaded question bank.
///   We reflect those three fields (cached <see cref="FieldInfo"/>) via <see cref="Plugin.Flags"/>.
/// - <c>QuizMasterQuestionsData.GetQuestions()</c> is PUBLIC (reference line 168384), so it is called
///   directly, returning <c>QuizMasterQuestion[]</c>.
/// - <c>QuizMasterQuestion</c> (reference line 168347) exposes PUBLIC fields read directly:
///     * <c>string question</c>               — the (raw) question text.
///     * <c>string[] answerSelections</c>     — the four options, index A=0/B=1/C=2/D=3.
///     * <c>[EnumFlag] JobAnswerButtonType correctAnswer</c> — the correct option(s).
///   The bit→index mapping (A→[0], B→[1], C→[2], D→[3]) is confirmed by
///   <c>QuizMasterTV.SetQuestionIndex_Internal</c> in the live decompile (lines 44898-44938).
/// - <c>JobAnswerButtonType</c> is a FLAGS enum { A=1, B=2, C=4, D=8 } (reference line 178384), so a
///   question can technically mark more than one correct bit — we iterate the bits and list each.
///
/// The on-screen TV text actually comes from the LOCALIZED strings (<c>questionStr</c> /
/// <c>answerSelectionsStr</c>, type <c>LocalizedString</c> from UnityEngine.Localization, which is NOT
/// in Game.dll and therefore cannot be named at compile time). We deliberately read the plain
/// <c>question</c> / <c>answerSelections</c> string[] instead, which is sufficient to identify the
/// answer and avoids referencing an unavailable type.
///
/// All game access is null-guarded and wrapped in try/catch so nothing can throw into the per-frame
/// hack loop. Reading TV state works on host and client alike: on a client the TV's
/// questionIndex/questionsData are populated via RPC, so the local player sees the live question.
/// </summary>
public class QuizMasterAnswers : BaseHack
{
    public override string Name => "(azza) Quiz Master Answers";

    public override string Description =>
        "Reveals the correct answer for the Quiz Master trivia job. While a question is showing on the " +
        "studio TV, the current question and its correct option (A/B/C/D) are displayed here so you " +
        "always answer right. Read-only — it never submits for you.";

    public override HacksTab HacksTab => Plugin.AzzaHacksTab;

    // Toggle so the per-frame read can be turned off when not needed.
    private UnityEngine.UI.Toggle enabledToggle;
    private Text statusLabel;

    // Cached reflected private fields of QuizMasterTV (names identical in 0.9.6.5 and live 1.0.0.3).
    private static FieldInfo questionIndexField;
    private static FieldInfo questionNumField;
    private static FieldInfo questionsDataField;
    private static bool fieldsResolved;

    private bool Enabled => enabledToggle == null || enabledToggle.isOn;

    public override void ConstructUI(GameObject root)
    {
        var ui = new HacksUIHelper(root);

        ui.AddSpacer(6);

        ui.CreateLabel("<b>Quiz Master Answers</b>");

        ui.AddSpacer(6);

        ui.CreateLabel(
            "Stand at the Quiz Master studio and start the trivia job. While a question is on the TV, " +
            "the correct option is shown below.");

        ui.AddSpacer(6);

        enabledToggle = ui.CreateToggle(
            "lstwo.QuizMasterAnswers.Enabled",
            "Reveal correct answer",
            null,
            true);

        ui.AddSpacer(6);

        statusLabel = ui.CreateLabel("");

        ui.AddSpacer(6);
    }

    public override void RefreshUI()
    {
    }

    public override void Update()
    {
        try
        {
            if (statusLabel == null)
            {
                return;
            }

            if (!Enabled)
            {
                SetStatus("Disabled.");
                return;
            }

            // QuizMasterTV is in the 0.9.6.5 reference, so it can be named directly.
            var tv = UnityEngine.Object.FindObjectOfType<QuizMasterTV>();
            if (tv == null)
            {
                SetStatus("No Quiz Master studio in this scene.");
                return;
            }

            if (!ResolveFields())
            {
                SetStatus("Quiz fields unavailable on this build.");
                return;
            }

            // questionIndex == -1 (sentinel) means no question is currently live on the TV.
            var questionIndex = questionIndexField.GetValue(tv) is int qi ? qi : -1;
            if (questionIndex < 0)
            {
                SetStatus("No active question.");
                return;
            }

            if (questionsDataField.GetValue(tv) is not QuizMasterQuestionsData questionsData || questionsData == null)
            {
                SetStatus("Question data not loaded yet.");
                return;
            }

            var questions = questionsData.GetQuestions();
            if (questions == null || questionIndex >= questions.Length)
            {
                SetStatus("Question data not loaded yet.");
                return;
            }

            var question = questions[questionIndex];
            if (question == null)
            {
                SetStatus("Question data not loaded yet.");
                return;
            }

            var questionNum = questionNumField.GetValue(tv) is int qn ? qn : (questionIndex + 1);

            SetStatus(BuildAnswerText(question, questionNum));
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            // Don't spam the label with the error; just indicate the read failed this frame.
            SetStatus("Could not read quiz state (see log).");
        }
    }

    /// <summary>
    /// Builds the "Question #n: ... | Correct: C) ..." status line. <c>correctAnswer</c> is an
    /// [EnumFlag] flags enum, so each set bit (A=1/B=2/C=4/D=8) is listed; the bit's option text comes
    /// from <c>answerSelections[log2(bit)]</c> (A→0, B→1, C→2, D→3).
    /// </summary>
    private static string BuildAnswerText(QuizMasterQuestion question, int questionNum)
    {
        var sb = new StringBuilder();

        sb.Append("Question #").Append(questionNum);

        if (!string.IsNullOrEmpty(question.question))
        {
            sb.Append(": ").Append(question.question);
        }

        sb.Append("\n<b>Correct: ");

        var selections = question.answerSelections;
        var correct = question.correctAnswer;
        var any = false;

        // Iterate the four possible answer bits in display order A,B,C,D.
        for (var optionIndex = 0; optionIndex < 4; optionIndex++)
        {
            var bit = (JobAnswerButtonType)(1 << optionIndex);
            if ((correct & bit) == 0)
            {
                continue;
            }

            if (any)
            {
                sb.Append(", ");
            }
            any = true;

            // Letter for this bit (A/B/C/D).
            sb.Append((char)('A' + optionIndex)).Append(')');

            if (selections != null && optionIndex < selections.Length && !string.IsNullOrEmpty(selections[optionIndex]))
            {
                sb.Append(' ').Append(selections[optionIndex]);
            }
        }

        if (!any)
        {
            // No correct bit set on this build's data — at least show that we read the question.
            sb.Append("(unknown)");
        }

        sb.Append("</b>");

        return sb.ToString();
    }

    /// <summary>
    /// Resolves and caches the three private QuizMasterTV fields once. Returns true if all three are
    /// present (field names are identical between 0.9.6.5 and live 1.0.0.3, so this resolves at runtime).
    /// </summary>
    private static bool ResolveFields()
    {
        if (fieldsResolved)
        {
            return questionIndexField != null && questionNumField != null && questionsDataField != null;
        }

        fieldsResolved = true;

        try
        {
            var t = typeof(QuizMasterTV);
            questionIndexField = t.GetField("questionIndex", Plugin.Flags);
            questionNumField = t.GetField("questionNum", Plugin.Flags);
            questionsDataField = t.GetField("questionsData", Plugin.Flags);
        }
        catch (Exception e)
        {
            Debug.LogException(e);
        }

        return questionIndexField != null && questionNumField != null && questionsDataField != null;
    }

    private void SetStatus(string text)
    {
        if (statusLabel != null && statusLabel.text != text)
        {
            statusLabel.text = text;
        }
    }
}
