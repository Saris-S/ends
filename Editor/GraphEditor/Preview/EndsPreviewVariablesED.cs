#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;

namespace ALTUSHKA.EasyNodeDialogSystem.Editor
{
    /// <summary> Owns preview values and local presets, G is read only when explicitly capturing initial values. </summary>
    internal sealed class EndsPreviewVariablesED
    {
        private readonly Dictionary<string, object> _values = new Dictionary<string, object>(StringComparer.Ordinal);
        internal IReadOnlyDictionary<string, object> Values => _values;

        internal EndsPreviewVariablesED(DialogDatabase database, bool fromRuntime = false)
        {
            var booleans = new HashSet<string>(G.GetBoolVariableNames(), StringComparer.Ordinal);
            var integers = new HashSet<string>(G.GetIntVariableNames(), StringComparer.Ordinal);
            var numbers = new HashSet<string>(G.GetFloatVariableNames(), StringComparer.Ordinal);
            var texts = new HashSet<string>(G.GetStringVariableNames(), StringComparer.Ordinal);

            foreach (VariableDefinition definition in database.Variables)
            {
                object value;

                if (definition.variableType == ConditionVariableType.Bool) value = definition.boolDefault;
                else if (definition.variableType == ConditionVariableType.Int) value = definition.intDefault;
                else if (definition.variableType == ConditionVariableType.Float) value = definition.floatDefault;
                else value = definition.stringDefault ?? "";

                if (fromRuntime)
                {
                    if (definition.variableType == ConditionVariableType.Bool && booleans.Contains(definition.variableName)) value = G.GetBool(definition.variableName);
                    else if (definition.variableType == ConditionVariableType.Int && integers.Contains(definition.variableName)) value = G.GetInt(definition.variableName);
                    else if (definition.variableType == ConditionVariableType.Float && numbers.Contains(definition.variableName)) value = G.GetFloat(definition.variableName);
                    else if (definition.variableType == ConditionVariableType.String && texts.Contains(definition.variableName)) value = G.GetString(definition.variableName);
                }

                _values.Add(definition.variableName, value);
            }
        }

        private EndsPreviewVariablesED() { }

        internal T Read<T>(string name)
        {
            if (name != null && _values.TryGetValue(name, out object value) && value is T typed) return typed;

            return default;
        }

        internal void Set(string name, object value)
        {
            if (!_values.TryGetValue(name, out object previous)) throw new ArgumentException("Unknown variable: " + name);
            if (value == null || value.GetType() != previous.GetType()) throw new ArgumentException("Variable type must remain unchanged: " + name);
            if (value is float number && (float.IsNaN(number) || float.IsInfinity(number))) throw new ArgumentException("Preview numbers must be finite: " + name);

            _values[name] = value;
        }

        internal EndsPreviewVariablesED Clone()
        {
            var copy = new EndsPreviewVariablesED();

            foreach (KeyValuePair<string, object> item in _values)
            {
                copy._values.Add(item.Key, item.Value);
            }

            return copy;
        }

        internal string ToJson()
        {
            EndsMcpJsonED json = EndsMcpJsonED.Obj();

            foreach (KeyValuePair<string, object> item in _values)
            {
                if (item.Value is bool boolean) json.Set(item.Key, EndsMcpJsonED.Boolean(boolean));
                else if (item.Value is int integer) json.Set(item.Key, EndsMcpJsonED.Num(integer));
                else if (item.Value is float number) json.Set(item.Key, EndsMcpJsonED.Num(number));
                else json.Set(item.Key, EndsMcpJsonED.Str((string)item.Value));
            }

            return json.Write();
        }

        internal void ApplyJson(string json)
        {
            EndsMcpJsonED saved = EndsMcpJsonED.Parse(json);

            foreach (string name in saved.Keys)
            {
                if (!_values.TryGetValue(name, out object previous)) continue;

                EndsMcpJsonED value = saved.Get(name);

                if (previous is bool && value.Type == EndsMcpJsonED.Kind.Bool) Set(name, value.Bool);
                else if (previous is int && value.Type == EndsMcpJsonED.Kind.Number && int.TryParse(value.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int integer)) Set(name, integer);
                else if (previous is float && value.Type == EndsMcpJsonED.Kind.Number && float.TryParse(value.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out float number)) Set(name, number);
                else if (previous is string && value.Type == EndsMcpJsonED.Kind.String) Set(name, value.Text);
            }
        }
    }
}
#endif