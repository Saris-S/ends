#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace ALTUSHKA.EasyNodeDialogSystem.Editor
{
    /// <summary> Editor-only execution fork over a database snapshot, it never instantiates a runtime runner or writes G. </summary>
    internal sealed class EndsDialogPreviewSessionED : IDisposable
    {
        private const int MAX_CHECKPOINTS = 512;
        private readonly List<Checkpoint> _history = new List<Checkpoint>();
        private readonly List<TraceEntry> _trace = new List<TraceEntry>();
        private readonly List<TraceEntry> _inspection = new List<TraceEntry>();
        private readonly List<LineVisit> _lineVisits = new List<LineVisit>();
        private readonly Dictionary<(string Dialog, string Node), IReadOnlyList<CharacterActionData>> _liveActions = new Dictionary<(string Dialog, string Node), IReadOnlyList<CharacterActionData>>();
        private int? _liveActionHash;
        private int _stageRevision;
        private HashSet<string> _automaticPath = new HashSet<string>(StringComparer.Ordinal);
        private EndsPreviewVariablesED _initial;
        private string _startDialog;
        private string _startNode;
        private bool _disposed;
        private int _lineRevision;
        internal DialogDatabase Snapshot { get; private set; }
        internal EndsPreviewVariablesED Variables { get; private set; }
        internal EndsPreviewVariablesED InitialValues => _initial;
        internal DialogEntry Dialog { get; private set; }
        internal DialogNode Node { get; private set; }
        internal DialogLinePresentation Line { get; private set; }
        internal EndsPreviewStageED Stage { get; private set; } = new EndsPreviewStageED();
        internal IReadOnlyList<TraceEntry> Trace => _trace;
        internal IReadOnlyList<TraceEntry> Inspection => _inspection;
        internal IReadOnlyList<Option> Options { get; private set; } = Array.Empty<Option>();
        internal string Language { get; set; }
        internal string StopReason { get; private set; }
        internal bool Stopped => StopReason != null;
        internal bool CanBack => _history.Count > 0;
        internal int LineRevision => _lineRevision;
        internal int StageRevision => _stageRevision;
        internal string StartDialog => _startDialog;

        internal sealed class Option
        {
            internal int Index;
            internal string Id;
            internal string Text;
            internal bool Available;
            internal string Reason;
            internal string Effects;
            internal string Summary;
            internal IReadOnlyList<TraceEntry> Conditions = Array.Empty<TraceEntry>();
            internal IReadOnlyList<TraceEntry> EffectDetails = Array.Empty<TraceEntry>();
        }

        internal sealed class TraceEntry
        {
            internal string Dialog;
            internal string Node;
            internal string Kind;
            internal string Text;
            internal bool? Result;
            internal bool Ignored;
            internal bool Skipped;
            internal string Variable;
            internal string Requirement;
            internal string CurrentValue;
            internal string NewValue;
            internal string Status;
        }

        private sealed class Check
        {
            internal string Name;
            internal ConditionVariableType Type;
            internal ConditionOperator Operator;
            internal object Target;
            internal DialogReferenceState Reference;
            internal bool Evaluable => !DialogReferenceUtility.IsMissing(Reference) && !string.IsNullOrEmpty(Name);
        }

        private sealed class Checkpoint
        {
            internal DialogEntry Dialog;
            internal DialogNode Node;
            internal DialogLinePresentation Line;
            internal EndsPreviewVariablesED Variables;
            internal EndsPreviewStageED Stage;
            internal IReadOnlyList<Option> Options;
            internal string StopReason;
            internal HashSet<string> AutomaticPath;
            internal int TraceCount;
            internal int LineCount;
        }

        private sealed class LineVisit
        {
            internal string DialogKey;
            internal string DialogName;
            internal string NodeId;
        }

        internal EndsDialogPreviewSessionED(DialogDatabase source, string dialogName, string nodeId = null, bool fromRuntime = false)
        {
            Snapshot = UnityEngine.Object.Instantiate(source);
            Snapshot.name = source.name + " (Preview)";
            Snapshot.hideFlags = HideFlags.HideAndDontSave;
            Language = Snapshot.CurrentLanguage;
            try
            {
                _initial = new EndsPreviewVariablesED(Snapshot, fromRuntime);
                Restart(dialogName, nodeId);
            }
            catch
            {
                UnityEngine.Object.DestroyImmediate(Snapshot);

                throw;
            }
        }

        internal void Restart(string dialogName = null, string nodeId = null)
        {
            if (dialogName != null)
            {
                _startDialog = dialogName;
                _startNode = nodeId;
            }

            Dialog = Snapshot.Dialogs.Find(dialog => dialog != null && dialog.dialogName == _startDialog);

            if (Dialog == null) throw new ArgumentException("Preview dialog does not exist: " + _startDialog);

            Variables = _initial.Clone();
            Stage = new EndsPreviewStageED();
            Line = null;
            Node = null;
            StopReason = null;
            Options = Array.Empty<Option>();
            _history.Clear();
            _trace.Clear();
            _lineVisits.Clear();
            _inspection.Clear();
            _automaticPath.Clear();
            _liveActionHash = null;
            _lineRevision++;
            DialogNode start = Dialog.nodes.Find(node => node != null && node.NodeType == NodeType.Start);
            string id = _startNode;

            if (string.IsNullOrEmpty(id)) id = start?.nodeId;
            if (string.IsNullOrEmpty(id)) Stop("Start node is missing.");
            else Enter(id);
        }

        internal void SetInitialValues(EndsPreviewVariablesED values)
        {
            _initial = values.Clone();
            Restart();
        }

        internal void ChangeVariable(string name, object value)
        {
            SaveCheckpoint();
            object previous = Variables.Values[name];
            Variables.Set(name, value);
            AddTrace("manual", name + ": " + Format(previous) + " -> " + Format(value));

            RefreshInspection();
        }

        internal void RefreshSource(DialogDatabase source)
        {
            DialogDatabase previous = Snapshot;
            DialogDatabase replacement = UnityEngine.Object.Instantiate(source);
            replacement.name = source.name + " (Preview)";
            replacement.hideFlags = HideFlags.HideAndDontSave;
            EndsPreviewVariablesED initial;
            EndsPreviewVariablesED current;

            try
            {
                initial = RebindValues(_initial, replacement);
                current = RebindValues(Variables, replacement);
            }
            catch
            {
                UnityEngine.Object.DestroyImmediate(replacement);

                throw;
            }

            Snapshot = replacement;
            DialogEntry start = FindDialog(previous.Dialogs.Find(dialog => dialog != null && dialog.dialogName == _startDialog));

            if (start != null) _startDialog = start.dialogName;

            _initial = initial;
            Variables = current;

            if (!Snapshot.AvailableLanguages.Contains(Language)) Language = Snapshot.CurrentLanguage;

            Dialog = FindDialog(Dialog);
            Node = Dialog?.nodes.Find(node => node != null && node.nodeId == Node?.nodeId);
            Line = RebindLine(Line, previous);

            foreach (Checkpoint state in _history)
            {
                state.Dialog = FindDialog(state.Dialog);
                state.Node = state.Dialog?.nodes.Find(node => node != null && node.nodeId == state.Node?.nodeId);
                state.Line = RebindLine(state.Line, previous);
                state.Variables = RebindValues(state.Variables);
            }

            _history.RemoveAll(state => state.Dialog == null || state.Node == null);
            var stage = new EndsPreviewStageED();
            int checkpointIndex = 0;

            for (int i = 0; i <= _lineVisits.Count; i++)
            {
                while (checkpointIndex < _history.Count && _history[checkpointIndex].LineCount == i)
                {
                    _history[checkpointIndex].Stage = stage.Clone();
                    checkpointIndex++;
                }

                if (i == _lineVisits.Count) break;

                LineVisit visit = _lineVisits[i];
                DialogEntry owner = Snapshot.Dialogs.Find(dialog => dialog != null && ((!string.IsNullOrEmpty(visit.DialogKey) && dialog.NodeIdentityKey == visit.DialogKey) || dialog.dialogName == visit.DialogName));
                DialogNode line = owner?.nodes.Find(node => node != null && node.nodeId == visit.NodeId);

                if (line?.LineData != null) stage.Apply(line.LineData.CharacterActions);
            }

            Stage = stage;
            _automaticPath.Clear();
            _liveActionHash = null;
            _lineRevision++;
            UnityEngine.Object.DestroyImmediate(previous);

            if (Dialog == null || Node == null) Stop("The current node was removed. Choose another start node or go Back.");

            RefreshInspection();
        }

        internal bool RefreshLiveActions(Func<string, string, IReadOnlyList<CharacterActionData>> readActions)
        {
            _liveActions.Clear();
            int hash = 17;

            foreach (LineVisit visit in _lineVisits)
            {
                var key = (visit.DialogKey ?? visit.DialogName, visit.NodeId);

                if (!_liveActions.TryGetValue(key, out IReadOnlyList<CharacterActionData> actions))
                {
                    actions = readActions(visit.DialogKey, visit.NodeId);

                    if (actions == null)
                    {
                        DialogEntry owner = Snapshot.Dialogs.Find(dialog => dialog != null && ((!string.IsNullOrEmpty(visit.DialogKey) && dialog.NodeIdentityKey == visit.DialogKey) || dialog.dialogName == visit.DialogName));
                        actions = owner?.nodes.Find(node => node != null && node.nodeId == visit.NodeId)?.LineData?.CharacterActions;
                    }

                    actions = actions ?? Array.Empty<CharacterActionData>();
                    _liveActions.Add(key, actions);
                }

                hash = unchecked(hash * 31 + key.GetHashCode());

                foreach (CharacterActionData action in actions)
                {
                    if (action == null) { hash = unchecked(hash * 31); continue; }

                    hash = unchecked(hash * 31 + (action.CharacterName, action.EmotionName, action.Action, action.Zoom, action.PosX, action.PosY, action.ReferenceState).GetHashCode());
                }
            }

            if (_liveActionHash == hash) return false;

            _liveActionHash = hash;
            var stage = new EndsPreviewStageED();

            foreach (LineVisit visit in _lineVisits)
            {
                var frozen = new List<CharacterActionData>();

                foreach (CharacterActionData action in _liveActions[(visit.DialogKey ?? visit.DialogName, visit.NodeId)])
                {
                    if (action == null) continue;

                    frozen.Add(new CharacterActionData { CharacterName = action.CharacterName, EmotionName = action.EmotionName, Action = action.Action, Zoom = action.Zoom, PosX = action.PosX, PosY = action.PosY, ReferenceState = action.ReferenceState });
                }

                stage.Apply(frozen);
            }

            Stage = stage;
            _stageRevision++;

            return true;
        }

        private DialogEntry FindDialog(DialogEntry previous)
        {
            if (previous == null) return null;

            return Snapshot.Dialogs.Find(dialog => dialog != null && ((!string.IsNullOrEmpty(previous.NodeIdentityKey) && dialog.NodeIdentityKey == previous.NodeIdentityKey) || dialog.dialogName == previous.dialogName));
        }

        private EndsPreviewVariablesED RebindValues(EndsPreviewVariablesED previous, DialogDatabase snapshot = null)
        {
            var values = new EndsPreviewVariablesED(snapshot ?? Snapshot);
            values.ApplyJson(previous.ToJson());

            return values;
        }

        private DialogLinePresentation RebindLine(DialogLinePresentation previous, DialogDatabase oldSnapshot)
        {
            if (previous == null) return null;

            DialogEntry owner = FindDialog(oldSnapshot.Dialogs.Find(dialog => dialog != null && dialog.dialogName == previous.DialogName));
            DialogNode node = owner?.nodes.Find(entry => entry != null && entry.nodeId == previous.NodeId);

            if (node?.LineData == null) return null;

            return BuildLine(owner, node);
        }

        internal void Step(bool checkpoint = true)
        {
            if (Stopped || Node == null || Node.NodeType == NodeType.Choice) return;

            if (checkpoint) SaveCheckpoint();

            try
            {
                switch (Node.NodeType)
                {
                    case NodeType.Start:
                        Enter(Node.StartData?.NextNodeId);
                        break;
                    case NodeType.Line:
                        Enter(Node.LineData?.NextNodeId);
                        break;
                    case NodeType.Condition:
                        if (Node.ConditionData == null) { Stop("Condition data is missing."); break; }

                        bool result = EvaluateNodeCondition(true, out _);
                        string next = Node.ConditionData.FalseNodeId;

                        if (result) next = Node.ConditionData.TrueNodeId;

                        AddTrace("branch", "Result " + result + ", next " + next);
                        Enter(next);
                        break;
                    case NodeType.Redirect:
                        Redirect();
                        break;
                }
            }
            catch (Exception exception)
            {
                Stop("Execution error: " + exception.Message);
            }
        }

        internal void Continue()
        {
            if (Stopped || Node == null || Node.NodeType == NodeType.Choice) return;

            SaveCheckpoint();
            Step(false);

            while (!Stopped && Node != null && Node.NodeType != NodeType.Line && Node.NodeType != NodeType.Choice)
            {
                Step(false);
            }
        }

        internal void Choose(int index, bool force = false)
        {
            if (Stopped || Node?.NodeType != NodeType.Choice) return;
            if (index < 0 || index >= Node.ChoiceData.Count) throw new ArgumentOutOfRangeException(nameof(index));

            Option option = null;

            foreach (Option candidate in Options)
            {
                if (candidate.Index == index) option = candidate;
            }

            if (option == null || !option.Available && !force) return;

            SaveCheckpoint();
            ChoiceNode choice = Node.ChoiceData[index];
            string kind = "choice";

            if (force) kind = "forced";

            AddTrace(kind, "Option " + (index + 1) + ": " + option.Text);

            try
            {
                foreach (ChoiceConsequence consequence in choice.ChoiceConsequence ?? new List<ChoiceConsequence>())
                {
                    if (consequence == null || string.IsNullOrEmpty(consequence.VariableName)) continue;
                    if (DialogReferenceUtility.IsMissing(consequence.ReferenceState)) { AddTrace("warning", "Ignored missing consequence: " + consequence.MissingReferenceLabel); continue; }
                    if (!consequence.IsOperationSupported) throw new InvalidOperationException("Unsupported consequence operation.");

                    object before = Read(consequence.VariableName, consequence.VariableType);
                    object after = EvaluateConsequence(consequence, before);

                    Variables.Set(consequence.VariableName, after);
                    AddTrace("effect", consequence.VariableName + ": " + Format(before) + " -> " + Format(after));
                }

                Enter(choice.NextNodeId);
            }
            catch (Exception exception)
            {
                Stop("Execution error: " + exception.Message);
            }
        }

        internal void Back()
        {
            if (!CanBack) return;

            Checkpoint state = _history[_history.Count - 1];
            _history.RemoveAt(_history.Count - 1);
            Dialog = state.Dialog;
            Node = state.Node;
            Line = state.Line;
            Variables = state.Variables;
            Stage = state.Stage;
            Options = state.Options;
            StopReason = state.StopReason;
            _automaticPath = state.AutomaticPath;
            _liveActionHash = null;
            _trace.RemoveRange(state.TraceCount, _trace.Count - state.TraceCount);
            _lineVisits.RemoveRange(state.LineCount, _lineVisits.Count - state.LineCount);
            RefreshLanguage();
            RefreshInspection();
        }

        private void SaveCheckpoint()
        {
            if (_history.Count >= MAX_CHECKPOINTS) _history.RemoveAt(0);

            _history.Add(new Checkpoint { Dialog = Dialog, Node = Node, Line = Line, Variables = Variables.Clone(), Stage = Stage.Clone(), Options = Options,
                StopReason = StopReason, TraceCount = _trace.Count, LineCount = _lineVisits.Count, AutomaticPath = new HashSet<string>(_automaticPath, StringComparer.Ordinal) });
        }

        private void Enter(string id)
        {
            Options = Array.Empty<Option>();

            if (string.IsNullOrEmpty(id)) { Stop("End of dialog."); return; }

            Node = Dialog.nodes.Find(node => node != null && node.nodeId == id);

            if (Node == null) { Stop("Missing node: " + id); return; }

            AddTrace("node", Node.NodeType + " " + Node.nodeId);
            bool waits = Node.NodeType == NodeType.Choice || Node.NodeType == NodeType.Line && Node.LineData != null && !Node.LineData.isInstant;

            if (waits) _automaticPath.Clear();
            else if (!_automaticPath.Add(Dialog.dialogName + "/" + Node.nodeId)) { Stop("Automatic transition cycle detected."); return; }

            if (Node.NodeType == NodeType.Line)
            {
                if (Node.LineData == null) { Stop("Line data is missing."); return; }

                Line = BuildLine(Dialog, Node);
                Stage.Apply(Line.CharacterActions);
                _lineVisits.Add(new LineVisit { DialogKey = Dialog.NodeIdentityKey, DialogName = Dialog.dialogName, NodeId = Node.nodeId });
                _lineRevision++;
                AddTrace("line", Line.SpeakerDisplayName + ": " + Line.Text);
            }
            else if (Node.NodeType == NodeType.Choice) InspectOptions();

            RefreshInspection();
        }

        private DialogLinePresentation BuildLine(DialogEntry dialog, DialogNode node)
        {
            LineNode line = node.LineData;
            Color color = Color.white;

            foreach (CharacterNameColor name in Snapshot.CharacterNameColors ?? new List<CharacterNameColor>())
            {
                if (name != null && name.Name == line.CharacterName) color = name.Color;
            }

            return new DialogLinePresentation { DialogName = dialog.dialogName, NodeId = node.nodeId, SpeakerKey = line.CharacterName, SpeakerDisplayName = line.GetSayerNameForLanguage(Language), Text = line.GetTextForLanguage(Language),
                SpeakerColor = color, VoiceClip = line.GetVoiceClipForLanguage(Language), IsInstant = line.isInstant, CharacterActions = line.CharacterActions };
        }

        internal void RefreshLanguage()
        {
            if (Line != null)
            {
                DialogEntry owner = Snapshot.Dialogs.Find(dialog => dialog != null && dialog.dialogName == Line.DialogName);
                DialogNode node = owner?.nodes.Find(entry => entry != null && entry.nodeId == Line.NodeId);

                if (node?.LineData != null) Line = BuildLine(owner, node);
            }

            if (Node?.NodeType == NodeType.Choice && !Stopped)
            {
                var translated = new List<Option>();

                foreach (Option option in Options)
                {
                    ChoiceText text = Node.ChoiceData[option.Index].Translations?.Find(entry => entry.LanguageCode == Language);
                    translated.Add(new Option { Index = option.Index, Id = option.Id, Available = option.Available, Reason = option.Reason, Effects = option.Effects, EffectDetails = option.EffectDetails, Summary = option.Summary, Conditions = option.Conditions, Text = text?.Text ?? "" });
                }

                Options = translated;
            }

            _lineRevision++;
        }

        private void Redirect()
        {
            RedirectNode redirect = Node.RedirectData;

            if (redirect == null || DialogReferenceUtility.IsMissing(redirect.DialogReferenceState)) { Stop("Redirect target is missing."); return; }

            DialogEntry target = Snapshot.Dialogs.Find(dialog => dialog != null && dialog.dialogName == redirect.TargetDialogName);

            if (target == null || !DialogEntryUtility.IsRedirectTargetCandidate(target)) { Stop("Invalid redirect target: " + redirect.TargetDialogName); return; }

            DialogNode start = target.nodes.Find(node => node != null && node.NodeType == NodeType.Start);

            if (string.IsNullOrEmpty(start?.StartData?.NextNodeId)) { Stop("Redirect target has no connected Start node."); return; }

            AddTrace("redirect", Dialog.dialogName + " -> " + target.dialogName);
            Dialog = target;
            Enter(start.StartData.NextNodeId);
        }

        private void InspectOptions(bool record = true)
        {
            var options = new List<Option>();

            for (int i = 0; i < (Node.ChoiceData?.Count ?? 0); i++)
            {
                ChoiceNode choice = Node.ChoiceData[i];

                if (choice == null) continue;

                var checks = new List<Check>();

                foreach (ChoiceCondition condition in choice.ChoiceCondition ?? new List<ChoiceCondition>())
                {
                    if (condition == null) continue;

                    checks.Add(Describe(condition.VariableName, condition.VariableType, condition.ConditionOperator, condition.BoolValue, condition.IntValue, condition.FloatValue, condition.StringValue, condition.ReferenceState));
                }

                var conditions = new List<TraceEntry>();
                bool available = Evaluate(checks, choice.IsAndLogic, "Option " + (i + 1), out string reason, out string summary, record, conditions);
                ChoiceText translation = choice.Translations?.Find(text => text.LanguageCode == Language);
                var effects = new List<string>();
                var effectDetails = new List<TraceEntry>();
                EndsPreviewVariablesED predicted = Variables.Clone();

                foreach (ChoiceConsequence consequence in choice.ChoiceConsequence ?? new List<ChoiceConsequence>())
                {
                    if (consequence == null) continue;

                    if (string.IsNullOrEmpty(consequence.VariableName) || DialogReferenceUtility.IsMissing(consequence.ReferenceState))
                    {
                        string status = "Ignored: the variable reference is missing.";

                        if (string.IsNullOrEmpty(consequence.VariableName)) status = "Ignored: no variable is selected.";

                        effects.Add(status);
                        effectDetails.Add(new TraceEntry { Variable = consequence.VariableName, Status = status, Text = status, Ignored = true });
                    }
                    else if (!consequence.IsOperationSupported)
                    {
                        string status = "Unsupported consequence operation: " + consequence.Operation;
                        effects.Add(status);
                        effectDetails.Add(new TraceEntry { Variable = consequence.VariableName, Status = status, Text = status, Result = false });
                    }
                    else if (predicted.Values.TryGetValue(consequence.VariableName, out object before))
                    {
                        try
                        {
                            object after = EvaluateConsequence(consequence, before);
                            predicted.Set(consequence.VariableName, after);
                            effects.Add(consequence.VariableName + ": " + Format(before) + " -> " + Format(after));
                            effectDetails.Add(new TraceEntry { Variable = consequence.VariableName, CurrentValue = Format(before), NewValue = Format(after) });
                        }
                        catch (Exception exception)
                        {
                            effects.Add("Execution error: " + exception.Message);
                            effectDetails.Add(new TraceEntry { Variable = consequence.VariableName, Status = exception.Message, Result = false });

                            break;
                        }
                    }
                }

                options.Add(new Option { Index = i, Id = choice.BlockId, Text = translation?.Text ?? "", Available = available, Reason = reason, Summary = summary, Conditions = conditions, EffectDetails = effectDetails, Effects = string.Join("\n", effects) });
            }

            Options = options;

            if (options.Count == 0 && !Stopped) Stop("Choice node has no options.");
            else if (record && !options.Exists(option => option.Available)) AddTrace("warning", "No available choices. Runtime ends here, the preview keeps locked choices visible for inspection and Force.");
        }

        private static object EvaluateConsequence(ChoiceConsequence consequence, object before)
        {
            if (consequence.VariableType == ConditionVariableType.Bool) return consequence.BoolValue;
            if (consequence.VariableType == ConditionVariableType.Int) return consequence.Evaluate((int)before);
            if (consequence.VariableType == ConditionVariableType.Float) return consequence.Evaluate((float)before);

            return consequence.StringValue ?? "";
        }

        private bool EvaluateNodeCondition(bool record, out string reason)
        {
            var checks = new List<Check>();

            foreach (DialogCondition condition in Node.ConditionData.DialogConditions ?? new List<DialogCondition>())
            {
                if (condition == null) continue;

                checks.Add(Describe(condition.VariableName, condition.VariableType, condition.ConditionOperator, condition.BoolValue, condition.IntValue, condition.FloatValue, condition.StringValue, condition.ReferenceState));
            }

            return Evaluate(checks, Node.ConditionData.IsAndLogic, "Condition", out reason, out _, record);
        }

        private void RefreshInspection()
        {
            _inspection.Clear();

            if (Node == null) return;

            if (Node.NodeType == NodeType.Choice)
            {
                InspectOptions(false);

                return;
            }

            string text = "";
            bool? decision = null;

            if (Node.NodeType == NodeType.Condition && Node.ConditionData != null)
            {
                bool result = EvaluateNodeCondition(false, out _);
                decision = result;
                string next = Node.ConditionData.FalseNodeId;

                if (result) next = Node.ConditionData.TrueNodeId;

                text = "Result: " + result + ", next: " + next;
            }
            else if (Node.NodeType == NodeType.Start) text = "Next: " + Node.StartData?.NextNodeId;
            else if (Node.NodeType == NodeType.Redirect) text = "Target: " + Node.RedirectData?.TargetDialogName;
            else if (Node.LineData != null)
            {
                text = "Next: " + Node.LineData.NextNodeId;
            }

            _inspection.Add(new TraceEntry { Dialog = Dialog?.dialogName, Node = Node.nodeId, Kind = "current", Text = text, Result = decision });
        }

        private static Check Describe(string name, ConditionVariableType type, ConditionOperator operation, bool boolean, int integer, float number, string text, DialogReferenceState reference)
        {
            object target = text;

            if (type == ConditionVariableType.Bool) target = boolean;
            else if (type == ConditionVariableType.Int) target = integer;
            else if (type == ConditionVariableType.Float) target = number;

            return new Check { Name = name, Type = type, Operator = operation, Target = target, Reference = reference };
        }

        private bool Evaluate(List<Check> checks, bool and, string label, out string reason, out string summary, bool record = true, List<TraceEntry> conditionDetails = null)
        {
            var evaluated = new Dictionary<Check, bool>();
            bool result = DialogConditionUtility.EvaluateWithAndOrLogic(checks, and, check => check.Evaluable, check =>
            {
                object value = Read(check.Name, check.Type);
                bool pass;

                if (check.Type == ConditionVariableType.Bool) pass = DialogConditionUtility.CompareConditionValues((bool)value, (bool)check.Target, check.Operator);
                else if (check.Type == ConditionVariableType.Int) pass = DialogConditionUtility.CompareConditionValues((int)value, (int)check.Target, check.Operator);
                else if (check.Type == ConditionVariableType.Float) pass = DialogConditionUtility.CompareConditionValues((float)value, (float)check.Target, check.Operator);
                else pass = DialogConditionUtility.CompareConditionValues((string)value, (string)check.Target, check.Operator);

                evaluated.Add(check, pass);

                return pass;
            });
            var details = new List<string>();
            int activeConditions = 0;

            foreach (Check check in checks)
            {
                bool? outcome = null;
                string detail;
                string requirement = "";
                string current = "";
                string status;

                if (!check.Evaluable)
                {
                    detail = "Ignored: " + check.Name + "\nThe variable reference is missing.";
                    status = "Ignored: variable reference is missing.";

                    if (string.IsNullOrEmpty(check.Name))
                    {
                        detail = "Ignored: unassigned condition.\nNo variable is selected.";
                        status = "Ignored: no variable selected.";
                    }
                }
                else
                {
                    activeConditions++;
                    current = Format(Read(check.Name, check.Type));
                    string target = Format(check.Target);

                    if (check.Type == ConditionVariableType.String)
                    {
                        current = "\"" + current + "\"";
                        target = "\"" + target + "\"";
                    }

                    requirement = "Must equal " + target + ".";

                    if (check.Operator == ConditionOperator.NotEquals) requirement = "Must not equal " + target + ".";
                    else if (check.Operator == ConditionOperator.GreaterThan) requirement = "Must be greater than " + target + ".";
                    else if (check.Operator == ConditionOperator.GreaterThanOrEquals) requirement = "Must be at least " + target + ".";
                    else if (check.Operator == ConditionOperator.LessThan) requirement = "Must be less than " + target + ".";
                    else if (check.Operator == ConditionOperator.LessThanOrEquals) requirement = "Must be at most " + target + ".";

                    if (check.Type == ConditionVariableType.Bool && check.Operator == ConditionOperator.Equals) requirement = "Must be " + target + ".";
                    else if (check.Type == ConditionVariableType.Bool && check.Operator == ConditionOperator.NotEquals) requirement = "Must not be " + target + ".";

                    if (evaluated.TryGetValue(check, out bool pass))
                    {
                        outcome = pass;
                        status = "Not met.";

                        if (pass) status = "Met.";

                        detail = "Checked: " + check.Name + "\n" + requirement + " Current value: " + current + ".\n" + status;
                    }
                    else
                    {
                        status = "Not checked (another condition already determined the result).";
                        detail = "Not checked: " + check.Name + "\n" + requirement + " Current value: " + current + ".\nAnother condition already determined the result.";
                    }
                }

                details.Add(detail);
                var inspection = new TraceEntry { Dialog = Dialog?.dialogName, Node = Node?.nodeId, Kind = "condition", Text = detail, Result = outcome, Ignored = !check.Evaluable,
                    Skipped = check.Evaluable && !outcome.HasValue, Variable = check.Name, Requirement = requirement, CurrentValue = current, Status = status };
                conditionDetails?.Add(inspection);

                if (record) AddTrace("condition", label + ", " + detail);
                else _inspection.Add(inspection);
            }

            summary = "";

            if (activeConditions == 0) summary = "No active visibility conditions.";
            else if (activeConditions >= 2)
            {
                if (and) summary = "All active conditions must be True (&&).";
                else summary = "At least one active condition must be True (||).";
            }

            if (!string.IsNullOrEmpty(summary)) details.Add(summary);

            reason = string.Join("\n", details);

            return result;
        }

        private object Read(string name, ConditionVariableType type)
        {
            if (type == ConditionVariableType.Bool) return Variables.Read<bool>(name);
            if (type == ConditionVariableType.Int) return Variables.Read<int>(name);
            if (type == ConditionVariableType.Float) return Variables.Read<float>(name);

            return Variables.Read<string>(name) ?? "";
        }

        internal static string Format(object value) => Convert.ToString(value, CultureInfo.InvariantCulture);

        private void AddTrace(string kind, string text)
        {
            _trace.Add(new TraceEntry { Dialog = Dialog?.dialogName, Node = Node?.nodeId, Kind = kind, Text = text });
        }

        private void Stop(string reason)
        {
            StopReason = reason;
            AddTrace("stop", reason);
        }

        public void Dispose()
        {
            if (_disposed) return;

            _disposed = true;
            UnityEngine.Object.DestroyImmediate(Snapshot);
        }
    }
}
#endif