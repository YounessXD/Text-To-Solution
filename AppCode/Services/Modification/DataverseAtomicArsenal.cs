using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Newtonsoft.Json;
using DataverseAI.TextToSolution.AppCode.Models;
using DataverseAI.TextToSolution.AppCode.Models.Modification.Contracts;

namespace DataverseAI.TextToSolution.AppCode.Services.Modification
{
    /// <summary>
    /// Provides deterministic C# code synthesis, resolution, and normalization for the 50-primitive
    /// Dataverse Atomic Arsenal (Metadata, Form XML, Client Rules/JS, Views, Dashboards, SiteMap, and Data Seeding).
    /// </summary>
    public static class DataverseAtomicArsenal
    {
        /// <summary>
        /// Resolves an attribute identifier (logical name or display label) against a TablePlan's live attributes.
        /// </summary>
        public static string ResolveFieldLogicalName(TablePlan table, string identifier)
        {
            if (string.IsNullOrWhiteSpace(identifier)) return string.Empty;
            string clean = identifier.Trim();

            if (table != null)
            {
                if (!string.IsNullOrWhiteSpace(table.PrimaryAttributeName) &&
                    (string.Equals(table.PrimaryAttributeName, clean, StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(table.PrimaryAttributeDisplayName, clean, StringComparison.OrdinalIgnoreCase)))
                {
                    return table.PrimaryAttributeName.Trim().ToLowerInvariant();
                }

                if (table.Attributes != null)
                {
                    var exactSchema = table.Attributes.FirstOrDefault(a =>
                        string.Equals(a.SchemaName, clean, StringComparison.OrdinalIgnoreCase));
                    if (exactSchema != null) return exactSchema.SchemaName.Trim().ToLowerInvariant();

                    var exactDisplay = table.Attributes.FirstOrDefault(a =>
                        string.Equals(a.DisplayName, clean, StringComparison.OrdinalIgnoreCase));
                    if (exactDisplay != null) return exactDisplay.SchemaName.Trim().ToLowerInvariant();

                    string normClean = DiffEngine.NormalizeForMatching(clean);
                    if (!string.IsNullOrEmpty(normClean))
                    {
                        var normMatch = table.Attributes.FirstOrDefault(a =>
                            DiffEngine.NormalizeForMatching(a.SchemaName) == normClean ||
                            DiffEngine.NormalizeForMatching(a.DisplayName) == normClean);
                        if (normMatch != null) return normMatch.SchemaName.Trim().ToLowerInvariant();
                    }
                }
            }

            return clean.ToLowerInvariant();
        }

        public static AttributePlan FindAttribute(TablePlan table, string identifier)
        {
            if (table == null || table.Attributes == null || string.IsNullOrWhiteSpace(identifier))
                return null;

            string clean = identifier.Trim();
            var exact = table.Attributes.FirstOrDefault(a =>
                string.Equals(a.SchemaName, clean, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(a.DisplayName, clean, StringComparison.OrdinalIgnoreCase));
            if (exact != null) return exact;

            string norm = DiffEngine.NormalizeForMatching(clean);
            if (!string.IsNullOrEmpty(norm))
            {
                return table.Attributes.FirstOrDefault(a =>
                    DiffEngine.NormalizeForMatching(a.SchemaName) == norm ||
                    DiffEngine.NormalizeForMatching(a.DisplayName) == norm);
            }
            return null;
        }

        private static string SanitizeIdentifier(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "item";
            var sb = new StringBuilder();
            foreach (char c in raw)
            {
                if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_')
                {
                    sb.Append(char.ToLowerInvariant(c));
                }
            }
            if (sb.Length == 0)
            {
                return "u" + Math.Abs(raw.GetHashCode()).ToString();
            }
            return sb.ToString();
        }

        private static string EscapeJsString(string s)
        {
            if (s == null) return string.Empty;
            return s.Replace("\\", "\\\\").Replace("'", "\\'").Replace("\r", "").Replace("\n", "\\n");
        }

        /// <summary>
        /// Synthesizes a Dataverse Client API JavaScript function for conditional field visibility + optional value clearing when hidden.
        /// </summary>
        public static string SynthesizeFieldVisibilityRuleJs(
            TablePlan table,
            AtomicOperationContract op,
            out string functionName,
            out string triggerFieldLogical)
        {
            string targetLogical = ResolveFieldLogicalName(table, op.Target);
            triggerFieldLogical = ResolveFieldLogicalName(table, op.TriggerField);

            functionName = !string.IsNullOrWhiteSpace(op.FunctionName)
                ? op.FunctionName.Trim()
                : string.Format("rule_vis_{0}_on_{1}", SanitizeIdentifier(targetLogical), SanitizeIdentifier(triggerFieldLogical));

            var targetFields = new List<string>();
            if (!string.IsNullOrWhiteSpace(targetLogical)) targetFields.Add(targetLogical);
            if (op.Fields != null)
            {
                foreach (var f in op.Fields)
                {
                    string rf = ResolveFieldLogicalName(table, f);
                    if (!string.IsNullOrWhiteSpace(rf) && !targetFields.Contains(rf))
                        targetFields.Add(rf);
                }
            }

            var triggerVals = (op.TriggerValues != null) ? op.TriggerValues : new List<string>();
            string jsTriggerArray = "[" + string.Join(", ", triggerVals.Select(v => "'" + EscapeJsString(v.Trim()) + "'")) + "]";
            bool showWhenMatched = op.Visible.HasValue ? op.Visible.Value : true;
            bool clearWhenHidden = op.ClearValueWhenHidden.HasValue ? op.ClearValueWhenHidden.Value : true;
            string opType = !string.IsNullOrWhiteSpace(op.OperatorType) ? op.OperatorType.Trim().ToLowerInvariant() : "in";

            var sb = new StringBuilder();
            sb.AppendLine(string.Format("function {0}(executionContext) {{", functionName));
            sb.AppendLine("    try {");
            sb.AppendLine("        var formContext = executionContext && executionContext.getFormContext ? executionContext.getFormContext() : Xrm.Page;");
            sb.AppendLine(string.Format("        var triggerAttr = formContext.getAttribute('{0}');", EscapeJsString(triggerFieldLogical)));
            sb.AppendLine("        var rawVal = triggerAttr ? triggerAttr.getValue() : null;");
            sb.AppendLine("        var textVal = (triggerAttr && typeof triggerAttr.getText === 'function') ? triggerAttr.getText() : null;");
            sb.AppendLine("        if (Array.isArray(rawVal) && rawVal.length > 0 && rawVal[0].name) { textVal = rawVal[0].name; }");
            sb.AppendLine(string.Format("        var expected = {0};", jsTriggerArray));
            sb.AppendLine("        var isMatch = false;");
            if (opType == "not_empty")
            {
                sb.AppendLine("        isMatch = (rawVal !== null && rawVal !== undefined && String(rawVal).trim() !== '');");
            }
            else if (opType == "not_equals" || opType == "not_in")
            {
                sb.AppendLine("        isMatch = !expected.some(function(item) {");
                sb.AppendLine("            var low = String(item).trim().toLowerCase();");
                sb.AppendLine("            return (textVal !== null && textVal !== undefined && String(textVal).trim().toLowerCase() === low) ||");
                sb.AppendLine("                   (rawVal !== null && rawVal !== undefined && String(rawVal).trim().toLowerCase() === low);");
                sb.AppendLine("        });");
            }
            else
            {
                sb.AppendLine("        isMatch = expected.some(function(item) {");
                sb.AppendLine("            var low = String(item).trim().toLowerCase();");
                sb.AppendLine("            return (textVal !== null && textVal !== undefined && String(textVal).trim().toLowerCase() === low) ||");
                sb.AppendLine("                   (rawVal !== null && rawVal !== undefined && String(rawVal).trim().toLowerCase() === low);");
                sb.AppendLine("        });");
            }
            sb.AppendLine(string.Format("        var shouldShow = {0} ? isMatch : !isMatch;", showWhenMatched ? "true" : "false"));

            string jsTargets = "[" + string.Join(", ", targetFields.Select(t => "'" + EscapeJsString(t) + "'")) + "]";
            sb.AppendLine(string.Format("        var targets = {0};", jsTargets));
            sb.AppendLine("        targets.forEach(function(fld) {");
            sb.AppendLine("            var ctrl = formContext.getControl(fld);");
            sb.AppendLine("            if (ctrl && typeof ctrl.setVisible === 'function') { ctrl.setVisible(shouldShow); }");
            sb.AppendLine("            var attr = formContext.getAttribute(fld);");
            sb.AppendLine("            if (attr && attr.controls && typeof attr.controls.forEach === 'function') {");
            sb.AppendLine("                attr.controls.forEach(function(c) { if (c && typeof c.setVisible === 'function') c.setVisible(shouldShow); });");
            sb.AppendLine("            }");
            if (clearWhenHidden)
            {
                sb.AppendLine("            if (!shouldShow && attr && attr.getValue() !== null) {");
                sb.AppendLine("                attr.setValue(null);");
                sb.AppendLine("            }");
            }
            sb.AppendLine("        });");
            sb.AppendLine("    } catch (e) { console.error('Visibility rule error:', e); }");
            sb.AppendLine("}");

            return sb.ToString();
        }

        /// <summary>
        /// Synthesizes a Dataverse Client API JavaScript function for conditional Section or Tab visibility based on a trigger field.
        /// Matches sections and tabs by both internal Name and Display Label so localized Arabic/French names work seamlessly.
        /// </summary>
        public static string SynthesizeSectionOrTabVisibilityRuleJs(
            TablePlan table,
            AtomicOperationContract op,
            out string functionName,
            out string triggerFieldLogical)
        {
            triggerFieldLogical = ResolveFieldLogicalName(table, op.TriggerField);
            var targets = new List<string>();
            if (!string.IsNullOrWhiteSpace(op.Section)) targets.Add(op.Section.Trim());
            if (!string.IsNullOrWhiteSpace(op.Tab)) targets.Add(op.Tab.Trim());
            if (!string.IsNullOrWhiteSpace(op.Target) && !targets.Contains(op.Target.Trim())) targets.Add(op.Target.Trim());
            if (op.Fields != null)
            {
                foreach (var f in op.Fields)
                {
                    if (!string.IsNullOrWhiteSpace(f) && !targets.Contains(f.Trim()))
                        targets.Add(f.Trim());
                }
            }

            string idSuffix = SanitizeIdentifier(string.Join("_", targets));
            functionName = !string.IsNullOrWhiteSpace(op.FunctionName)
                ? op.FunctionName.Trim()
                : string.Format("rule_secvis_{0}_on_{1}", idSuffix, SanitizeIdentifier(triggerFieldLogical));

            var triggerVals = (op.TriggerValues != null) ? op.TriggerValues : new List<string>();
            string jsTriggerArray = "[" + string.Join(", ", triggerVals.Select(v => "'" + EscapeJsString(v.Trim()) + "'")) + "]";
            string jsTargetsArray = "[" + string.Join(", ", targets.Select(t => "'" + EscapeJsString(t) + "'")) + "]";

            // Default for "hide section when phase is X": if op.Visible is false, when matched -> false, else -> true
            bool visibleWhenMatched = op.Visible.HasValue ? op.Visible.Value : false;

            var sb = new StringBuilder();
            sb.AppendLine(string.Format("function {0}(executionContext) {{", functionName));
            sb.AppendLine("    try {");
            sb.AppendLine("        var formContext = executionContext && executionContext.getFormContext ? executionContext.getFormContext() : Xrm.Page;");
            sb.AppendLine(string.Format("        var triggerAttr = formContext.getAttribute('{0}');", EscapeJsString(triggerFieldLogical)));
            sb.AppendLine("        var rawVal = triggerAttr ? triggerAttr.getValue() : null;");
            sb.AppendLine("        var textVal = (triggerAttr && typeof triggerAttr.getText === 'function') ? triggerAttr.getText() : null;");
            sb.AppendLine("        if (Array.isArray(rawVal) && rawVal.length > 0 && rawVal[0].name) { textVal = rawVal[0].name; }");
            sb.AppendLine(string.Format("        var expected = {0};", jsTriggerArray));
            sb.AppendLine("        var isMatch = expected.some(function(item) {");
            sb.AppendLine("            var low = String(item).trim().toLowerCase();");
            sb.AppendLine("            return (textVal !== null && textVal !== undefined && String(textVal).trim().toLowerCase() === low) ||");
            sb.AppendLine("                   (rawVal !== null && rawVal !== undefined && String(rawVal).trim().toLowerCase() === low);");
            sb.AppendLine("        });");
            sb.AppendLine(string.Format("        var targetVisibility = isMatch ? {0} : {1};",
                visibleWhenMatched ? "true" : "false",
                visibleWhenMatched ? "false" : "true"));
            sb.AppendLine(string.Format("        var targetNames = {0};", jsTargetsArray));
            sb.AppendLine("        if (!formContext.ui || !formContext.ui.tabs) return;");
            sb.AppendLine("        var allTabs = formContext.ui.tabs.get();");
            sb.AppendLine("        targetNames.forEach(function(tgt) {");
            sb.AppendLine("            var lowTgt = String(tgt).trim().toLowerCase();");
            sb.AppendLine("            allTabs.forEach(function(tab) {");
            sb.AppendLine("                var tName = (tab.getName ? tab.getName() : '') || '';");
            sb.AppendLine("                var tLabel = (tab.getLabel ? tab.getLabel() : '') || '';");
            sb.AppendLine("                if (tName.toLowerCase() === lowTgt || tLabel.toLowerCase() === lowTgt) {");
            sb.AppendLine("                    tab.setVisible(targetVisibility);");
            sb.AppendLine("                }");
            sb.AppendLine("                if (tab.sections && typeof tab.sections.get === 'function') {");
            sb.AppendLine("                    tab.sections.get().forEach(function(sec) {");
            sb.AppendLine("                        var sName = (sec.getName ? sec.getName() : '') || '';");
            sb.AppendLine("                        var sLabel = (sec.getLabel ? sec.getLabel() : '') || '';");
            sb.AppendLine("                        if (sName.toLowerCase() === lowTgt || sLabel.toLowerCase() === lowTgt) {");
            sb.AppendLine("                            sec.setVisible(targetVisibility);");
            sb.AppendLine("                        }");
            sb.AppendLine("                    });");
            sb.AppendLine("                }");
            sb.AppendLine("            });");
            sb.AppendLine("        });");
            sb.AppendLine("    } catch (e) { console.error('Section/Tab visibility rule error:', e); }");
            sb.AppendLine("}");

            return sb.ToString();
        }

        /// <summary>
        /// Synthesizes a Dataverse Client API JavaScript function that dynamically filters Choice (OptionSet) options
        /// at runtime (using removeOption / addOption) based on a trigger field value, preserving database metadata.
        /// </summary>
        public static string SynthesizeDynamicOptionFilterRuleJs(
            TablePlan table,
            AtomicOperationContract op,
            out string functionName,
            out string triggerFieldLogical)
        {
            string targetLogical = ResolveFieldLogicalName(table, op.Target);
            triggerFieldLogical = ResolveFieldLogicalName(table, op.TriggerField);

            functionName = !string.IsNullOrWhiteSpace(op.FunctionName)
                ? op.FunctionName.Trim()
                : string.Format("rule_optfilter_{0}_on_{1}", SanitizeIdentifier(targetLogical), SanitizeIdentifier(triggerFieldLogical));

            var triggerVals = (op.TriggerValues != null) ? op.TriggerValues : new List<string>();
            var filterOpts = (op.Options != null) ? op.Options : new List<string>();

            string jsTriggerArray = "[" + string.Join(", ", triggerVals.Select(v => "'" + EscapeJsString(v.Trim()) + "'")) + "]";
            string jsFilterOpts = "[" + string.Join(", ", filterOpts.Select(v => "'" + EscapeJsString(v.Trim()) + "'")) + "]";
            string cacheKey = "__origOpts_" + SanitizeIdentifier(targetLogical);
            bool keepOnlyMode = string.Equals(op.OperatorType, "keep_only", StringComparison.OrdinalIgnoreCase);

            var sb = new StringBuilder();
            sb.AppendLine(string.Format("function {0}(executionContext) {{", functionName));
            sb.AppendLine("    try {");
            sb.AppendLine("        var formContext = executionContext && executionContext.getFormContext ? executionContext.getFormContext() : Xrm.Page;");
            sb.AppendLine(string.Format("        var targetAttr = formContext.getAttribute('{0}');", EscapeJsString(targetLogical)));
            sb.AppendLine(string.Format("        var targetCtrl = formContext.getControl('{0}');", EscapeJsString(targetLogical)));
            sb.AppendLine("        if (!targetAttr || !targetCtrl || typeof targetAttr.getOptions !== 'function') return;");
            sb.AppendLine(string.Format("        if (!window.{0}) {{ window.{0} = targetAttr.getOptions(); }}", cacheKey));
            sb.AppendLine(string.Format("        var allOptions = window.{0} || [];", cacheKey));
            sb.AppendLine(string.Format("        var triggerAttr = formContext.getAttribute('{0}');", EscapeJsString(triggerFieldLogical)));
            sb.AppendLine("        var rawVal = triggerAttr ? triggerAttr.getValue() : null;");
            sb.AppendLine("        var textVal = (triggerAttr && typeof triggerAttr.getText === 'function') ? triggerAttr.getText() : null;");
            sb.AppendLine(string.Format("        var expectedTriggers = {0};", jsTriggerArray));
            sb.AppendLine(string.Format("        var targetOptionLabels = {0};", jsFilterOpts));
            sb.AppendLine("        var isMatch = expectedTriggers.some(function(item) {");
            sb.AppendLine("            var low = String(item).trim().toLowerCase();");
            sb.AppendLine("            return (textVal !== null && textVal !== undefined && String(textVal).trim().toLowerCase() === low) ||");
            sb.AppendLine("                   (rawVal !== null && rawVal !== undefined && String(rawVal).trim().toLowerCase() === low);");
            sb.AppendLine("        });");
            sb.AppendLine("        var currentVal = targetAttr.getValue();");
            sb.AppendLine("        if (typeof targetCtrl.clearOptions === 'function') {");
            sb.AppendLine("            targetCtrl.clearOptions();");
            sb.AppendLine("            allOptions.forEach(function(opt) { if (opt && opt.text) targetCtrl.addOption(opt); });");
            sb.AppendLine("        }");
            sb.AppendLine("        if (isMatch) {");
            sb.AppendLine("            allOptions.forEach(function(opt) {");
            sb.AppendLine("                if (!opt) return;");
            sb.AppendLine("                var optText = String(opt.text || '').trim().toLowerCase();");
            sb.AppendLine("                var optVal = String(opt.value || '').trim().toLowerCase();");
            sb.AppendLine("                var inList = targetOptionLabels.some(function(lbl) {");
            sb.AppendLine("                    var l = String(lbl).trim().toLowerCase();");
            sb.AppendLine("                    return l === optText || l === optVal;");
            sb.AppendLine("                });");
            if (keepOnlyMode)
            {
                sb.AppendLine("                if (!inList && typeof targetCtrl.removeOption === 'function') { targetCtrl.removeOption(opt.value); }");
            }
            else
            {
                sb.AppendLine("                if (inList && typeof targetCtrl.removeOption === 'function') { targetCtrl.removeOption(opt.value); }");
            }
            sb.AppendLine("            });");
            sb.AppendLine("        }");
            sb.AppendLine("        if (currentVal !== null && currentVal !== undefined) { targetAttr.setValue(currentVal); }");
            sb.AppendLine("    } catch (e) { console.error('Dynamic option filter rule error:', e); }");
            sb.AppendLine("}");

            return sb.ToString();
        }

        /// <summary>
        /// Synthesizes a Dataverse Client API JavaScript function for field validation (min/max range or regex pattern).
        /// </summary>
        public static string SynthesizeFieldValidationRuleJs(
            TablePlan table,
            AtomicOperationContract op,
            out string functionName,
            out string targetFieldLogical)
        {
            targetFieldLogical = ResolveFieldLogicalName(table, op.Target);
            functionName = !string.IsNullOrWhiteSpace(op.FunctionName)
                ? op.FunctionName.Trim()
                : string.Format("rule_validate_{0}", SanitizeIdentifier(targetFieldLogical));

            string errMsg = !string.IsNullOrWhiteSpace(op.ErrorMessage)
                ? op.ErrorMessage.Trim()
                : string.Format("Invalid value for {0}.", targetFieldLogical);
            string notifId = "notif_" + SanitizeIdentifier(targetFieldLogical);

            var sb = new StringBuilder();
            sb.AppendLine(string.Format("function {0}(executionContext) {{", functionName));
            sb.AppendLine("    try {");
            sb.AppendLine("        var formContext = executionContext && executionContext.getFormContext ? executionContext.getFormContext() : Xrm.Page;");
            sb.AppendLine(string.Format("        var attr = formContext.getAttribute('{0}');", EscapeJsString(targetFieldLogical)));
            sb.AppendLine(string.Format("        var ctrl = formContext.getControl('{0}');", EscapeJsString(targetFieldLogical)));
            sb.AppendLine("        if (!attr || !ctrl) return;");
            sb.AppendLine("        var val = attr.getValue();");
            sb.AppendLine("        var isValid = true;");
            sb.AppendLine("        if (val !== null && val !== undefined && val !== '') {");
            if (op.MinValue.HasValue)
            {
                sb.AppendLine(string.Format("            if (Number(val) < {0}) isValid = false;", op.MinValue.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            }
            if (op.MaxValue.HasValue)
            {
                sb.AppendLine(string.Format("            if (Number(val) > {0}) isValid = false;", op.MaxValue.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            }
            if (!string.IsNullOrWhiteSpace(op.RegexPattern))
            {
                sb.AppendLine(string.Format("            var rx = new RegExp('{0}');", EscapeJsString(op.RegexPattern)));
                sb.AppendLine("            if (!rx.test(String(val))) isValid = false;");
            }
            sb.AppendLine("        }");
            sb.AppendLine("        if (!isValid) {");
            sb.AppendLine(string.Format("            ctrl.setNotification('{0}', '{1}');", EscapeJsString(errMsg), notifId));
            sb.AppendLine("        } else {");
            sb.AppendLine(string.Format("            ctrl.clearNotification('{0}');", notifId));
            sb.AppendLine("        }");
            sb.AppendLine("    } catch (e) { console.error('Validation rule error:', e); }");
            sb.AppendLine("}");

            return sb.ToString();
        }

        /// <summary>
        /// Synthesizes a complete, responsive HTML5 Dashboard WebResource (with Today / This Week / Custom Range filters,
        /// day grouping, remaining-days calculation, and <= 3 days urgent highlighting) when raw HTML is not explicitly supplied.
        /// </summary>
        public static string SynthesizeHtmlDashboardWebResource(
            TablePlan table,
            AtomicOperationContract op,
            string publisherPrefix)
        {
            if (!string.IsNullOrWhiteSpace(op.HtmlContent) &&
                (op.HtmlContent.IndexOf("<html", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 op.HtmlContent.IndexOf("<!DOCTYPE", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                return op.HtmlContent;
            }

            string entityName = (table != null && !string.IsNullOrWhiteSpace(table.SchemaName))
                ? table.SchemaName.ToLowerInvariant().Trim()
                : "incident";
            string title = !string.IsNullOrWhiteSpace(op.DisplayName)
                ? op.DisplayName.Trim()
                : (table != null ? table.DisplayName + " — Global Deadline Dashboard" : "Global Appeal Deadlines Dashboard (أجال الطعن)");

            string primaryAttr = (table != null && !string.IsNullOrWhiteSpace(table.PrimaryAttributeName))
                ? table.PrimaryAttributeName.ToLowerInvariant().Trim()
                : "name";

            var cols = new List<string>();
            if (op.Fields != null && op.Fields.Count > 0)
            {
                foreach (var f in op.Fields)
                {
                    string rf = ResolveFieldLogicalName(table, f);
                    if (!string.IsNullOrWhiteSpace(rf) && !cols.Contains(rf))
                        cols.Add(rf);
                }
            }
            if (cols.Count == 0 && table != null && table.Attributes != null)
            {
                foreach (var a in table.Attributes.Take(6))
                {
                    if (!string.IsNullOrWhiteSpace(a.SchemaName) && !cols.Contains(a.SchemaName))
                        cols.Add(a.SchemaName);
                }
            }
            if (!cols.Contains(primaryAttr)) cols.Insert(0, primaryAttr);

            string deadlineField = !string.IsNullOrWhiteSpace(op.SortAttribute)
                ? ResolveFieldLogicalName(table, op.SortAttribute)
                : (cols.FirstOrDefault(c => c.IndexOf("date", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                            c.IndexOf("echeance", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                            c.IndexOf("delai", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                            c.IndexOf("appeal", StringComparison.OrdinalIgnoreCase) >= 0) ?? "createdon");

            string notifDateField = !string.IsNullOrWhiteSpace(op.TriggerField)
                ? ResolveFieldLogicalName(table, op.TriggerField)
                : deadlineField;

            string jsColsArray = "[" + string.Join(", ", cols.Select(c => "'" + EscapeJsString(c) + "'")) + "]";

            var html = new StringBuilder();
            html.AppendLine("<!DOCTYPE html>");
            html.AppendLine("<html lang=\"ar\" dir=\"auto\">");
            html.AppendLine("<head>");
            html.AppendLine("  <meta charset=\"utf-8\" />");
            html.AppendLine("  <title>" + System.Security.SecurityElement.Escape(title) + "</title>");
            html.AppendLine("  <style>");
            html.AppendLine("    body { font-family: 'Segoe UI', Tahoma, Arial, sans-serif; margin: 0; padding: 16px; background: #f8fafc; color: #1e293b; }");
            html.AppendLine("    .header { display: flex; justify-content: space-between; align-items: center; background: #fff; padding: 14px 20px; border-radius: 8px; box-shadow: 0 1px 3px rgba(0,0,0,0.08); margin-bottom: 16px; }");
            html.AppendLine("    .header h2 { margin: 0; font-size: 18px; color: #0f172a; }");
            html.AppendLine("    .filters { display: flex; gap: 8px; align-items: center; flex-wrap: wrap; }");
            html.AppendLine("    .btn { border: 1px solid #cbd5e1; background: #fff; padding: 6px 12px; border-radius: 6px; cursor: pointer; font-size: 13px; font-weight: 600; color: #334155; }");
            html.AppendLine("    .btn.active, .btn:hover { background: #0284c7; color: #fff; border-color: #0284c7; }");
            html.AppendLine("    input[type='date'] { border: 1px solid #cbd5e1; border-radius: 6px; padding: 5px 8px; font-size: 13px; }");
            html.AppendLine("    .day-group { background: #e2e8f0; padding: 8px 14px; font-weight: 700; border-radius: 6px; margin-top: 14px; color: #0f172a; }");
            html.AppendLine("    table { width: 100%; border-collapse: collapse; background: #fff; border-radius: 8px; overflow: hidden; box-shadow: 0 1px 2px rgba(0,0,0,0.05); margin-top: 6px; }");
            html.AppendLine("    th, td { padding: 10px 12px; text-align: start; border-bottom: 1px solid #f1f5f9; font-size: 13px; }");
            html.AppendLine("    th { background: #f1f5f9; font-weight: 600; color: #475569; }");
            html.AppendLine("    tr.urgent { background: #fef2f2 !important; color: #991b1b; font-weight: 600; }");
            html.AppendLine("    .badge-urgent { background: #dc2626; color: #fff; padding: 2px 8px; border-radius: 12px; font-size: 11px; }");
            html.AppendLine("    .badge-ok { background: #059669; color: #fff; padding: 2px 8px; border-radius: 12px; font-size: 11px; }");
            html.AppendLine("  </style>");
            html.AppendLine("</head>");
            html.AppendLine("<body>");
            html.AppendLine("  <div class=\"header\">");
            html.AppendLine("    <h2>📅 " + System.Security.SecurityElement.Escape(title) + "</h2>");
            html.AppendLine("    <div class=\"filters\">");
            html.AppendLine("      <button class=\"btn active\" onclick=\"setFilter('all', this)\">All / الكل</button>");
            html.AppendLine("      <button class=\"btn\" onclick=\"setFilter('today', this)\">Today / اليوم</button>");
            html.AppendLine("      <button class=\"btn\" onclick=\"setFilter('week', this)\">This Week / هذا الأسبوع</button>");
            html.AppendLine("      <input type=\"date\" id=\"dtFrom\" onchange=\"setFilter('custom')\" />");
            html.AppendLine("      <input type=\"date\" id=\"dtTo\" onchange=\"setFilter('custom')\" />");
            html.AppendLine("    </div>");
            html.AppendLine("  </div>");
            html.AppendLine("  <div id=\"dashboardContainer\">Loading deadlines...</div>");
            html.AppendLine("  <script>");
            html.AppendLine(string.Format("    var ENTITY_NAME = '{0}';", EscapeJsString(entityName)));
            html.AppendLine(string.Format("    var DEADLINE_FIELD = '{0}';", EscapeJsString(deadlineField)));
            html.AppendLine(string.Format("    var NOTIF_FIELD = '{0}';", EscapeJsString(notifDateField)));
            html.AppendLine(string.Format("    var DISPLAY_COLS = {0};", jsColsArray));
            html.AppendLine("    var allRecords = [];");
            html.AppendLine("    var currentMode = 'all';");
            html.AppendLine("    function getXrmWebApi() {");
            html.AppendLine("      if (window.Xrm && window.Xrm.WebApi) return window.Xrm.WebApi;");
            html.AppendLine("      if (window.parent && window.parent.Xrm && window.parent.Xrm.WebApi) return window.parent.Xrm.WebApi;");
            html.AppendLine("      return null;");
            html.AppendLine("    }");
            html.AppendLine("    function setFilter(mode, btn) {");
            html.AppendLine("      currentMode = mode;");
            html.AppendLine("      if (btn) {");
            html.AppendLine("        var btns = document.querySelectorAll('.btn');");
            html.AppendLine("        for (var i = 0; i < btns.length; i++) btns[i].classList.remove('active');");
            html.AppendLine("        btn.classList.add('active');");
            html.AppendLine("      }");
            html.AppendLine("      renderDashboard();");
            html.AppendLine("    }");
            html.AppendLine("    function renderDashboard() {");
            html.AppendLine("      var container = document.getElementById('dashboardContainer');");
            html.AppendLine("      var now = new Date(); now.setHours(0,0,0,0);");
            html.AppendLine("      var fromDate = document.getElementById('dtFrom').value ? new Date(document.getElementById('dtFrom').value) : null;");
            html.AppendLine("      var toDate = document.getElementById('dtTo').value ? new Date(document.getElementById('dtTo').value) : null;");
            html.AppendLine("      var filtered = allRecords.filter(function(r) {");
            html.AppendLine("        if (!r[NOTIF_FIELD] && !r[DEADLINE_FIELD]) return false;");
            html.AppendLine("        var d = new Date(r[DEADLINE_FIELD] || r[NOTIF_FIELD]); d.setHours(0,0,0,0);");
            html.AppendLine("        if (isNaN(d.getTime())) return false;");
            html.AppendLine("        if (currentMode === 'today') return d.getTime() === now.getTime();");
            html.AppendLine("        if (currentMode === 'week') { var w = new Date(now); w.setDate(now.getDate() + 7); return d >= now && d <= w; }");
            html.AppendLine("        if (currentMode === 'custom') {");
            html.AppendLine("          if (fromDate && d < fromDate) return false;");
            html.AppendLine("          if (toDate && d > toDate) return false;");
            html.AppendLine("        }");
            html.AppendLine("        return true;");
            html.AppendLine("      });");
            html.AppendLine("      filtered.sort(function(a, b) { return new Date(a[DEADLINE_FIELD] || a[NOTIF_FIELD]) - new Date(b[DEADLINE_FIELD] || b[NOTIF_FIELD]); });");
            html.AppendLine("      if (filtered.length === 0) { container.innerHTML = '<p>No matching active deadline records found.</p>'; return; }");
            html.AppendLine("      var groups = {};");
            html.AppendLine("      filtered.forEach(function(r) {");
            html.AppendLine("        var dayKey = new Date(r[DEADLINE_FIELD] || r[NOTIF_FIELD]).toISOString().split('T')[0];");
            html.AppendLine("        if (!groups[dayKey]) groups[dayKey] = [];");
            html.AppendLine("        groups[dayKey].push(r);");
            html.AppendLine("      });");
            html.AppendLine("      var out = '';");
            html.AppendLine("      Object.keys(groups).forEach(function(day) {");
            html.AppendLine("        out += '<div class=\"day-group\">📅 ' + day + ' (' + groups[day].length + ')</div>';");
            html.AppendLine("        out += '<table><thead><tr>';");
            html.AppendLine("        DISPLAY_COLS.forEach(function(c) { out += '<th>' + c + '</th>'; });");
            html.AppendLine("        out += '<th>Remaining Days / الأيام المتبقية</th></tr></thead><tbody>';");
            html.AppendLine("        groups[day].forEach(function(rec) {");
            html.AppendLine("          var dl = new Date(rec[DEADLINE_FIELD] || rec[NOTIF_FIELD]); dl.setHours(0,0,0,0);");
            html.AppendLine("          var remDays = Math.ceil((dl - now) / 86400000);");
            html.AppendLine("          var isUrgent = remDays <= 3;");
            html.AppendLine("          out += '<tr class=\"' + (isUrgent ? 'urgent' : '') + '\">';");
            html.AppendLine("          DISPLAY_COLS.forEach(function(c) {");
            html.AppendLine("            var fmt = rec[c + '@OData.Community.Display.V1.FormattedValue'] || rec[c] || '-';");
            html.AppendLine("            out += '<td>' + fmt + '</td>';");
            html.AppendLine("          });");
            html.AppendLine("          var badge = isUrgent ? '<span class=\"badge-urgent\">⚠️ ' + remDays + ' d</span>' : '<span class=\"badge-ok\">' + remDays + ' d</span>';");
            html.AppendLine("          out += '<td>' + badge + '</td></tr>';");
            html.AppendLine("        });");
            html.AppendLine("        out += '</tbody></table>';");
            html.AppendLine("      });");
            html.AppendLine("      container.innerHTML = out;");
            html.AppendLine("    }");
            html.AppendLine("    function loadData() {");
            html.AppendLine("      var api = getXrmWebApi();");
            html.AppendLine("      if (!api) { renderDashboard(); return; }");
            html.AppendLine("      api.retrieveMultipleRecords(ENTITY_NAME, '?$filter=statecode eq 0').then(function(res) {");
            html.AppendLine("        allRecords = res.entities || [];");
            html.AppendLine("        renderDashboard();");
            html.AppendLine("      }, function(err) { document.getElementById('dashboardContainer').innerText = 'Error loading data: ' + err.message; });");
            html.AppendLine("    }");
            html.AppendLine("    window.onload = loadData;");
            html.AppendLine("  </script>");
            html.AppendLine("</body>");
            html.AppendLine("</html>");

            return html.ToString();
        }

        // =========================================================================================
        // 25-PRIMITIVE SURGICAL PUBLIC VIEW (savedquery layoutxml & fetchxml) ENGINE
        // Preserves 100% of existing view columns and filters unless explicitly instructed otherwise!
        // =========================================================================================

        public static bool ApplySurgicalViewPatch(
            TablePlan table,
            AtomicOperationContract op,
            ref string layoutXml,
            ref string fetchXml,
            Func<string, string, string> optionValueResolver = null,
            bool autoHealTruncatedCustomView = true)
        {
            if (op == null || string.IsNullOrWhiteSpace(op.Op)) return false;

            string entityName = (table != null && !string.IsNullOrWhiteSpace(table.SchemaName))
                ? table.SchemaName.ToLowerInvariant().Trim()
                : "account";
            string primaryKey = entityName + "id";
            string primaryName = (table != null && !string.IsNullOrWhiteSpace(table.PrimaryAttributeName))
                ? table.PrimaryAttributeName.ToLowerInvariant().Trim()
                : (entityName.Contains("_") ? entityName.Split('_')[0] + "_name" : "name");

            XDocument layoutDoc = ParseOrInitializeLayoutXml(layoutXml, primaryKey, primaryName);
            XDocument fetchDoc = ParseOrInitializeFetchXml(fetchXml, entityName, primaryKey, primaryName);

            bool layoutChanged = ApplySurgicalViewLayoutPatch(layoutDoc, table, op, primaryKey, primaryName, autoHealTruncatedCustomView);
            bool fetchChanged = ApplySurgicalViewFetchXmlPatch(fetchDoc, layoutDoc, table, op, primaryKey, primaryName, optionValueResolver);

            if (layoutChanged)
            {
                EnsureViewFetchAttributes(layoutDoc, fetchDoc, primaryKey);
                fetchChanged = true;
            }

            if (layoutChanged || fetchChanged)
            {
                layoutXml = layoutDoc.ToString(SaveOptions.DisableFormatting);
                fetchXml = fetchDoc.ToString(SaveOptions.DisableFormatting);
                return true;
            }

            return false;
        }

        public static XDocument ParseOrInitializeLayoutXml(string rawLayoutXml, string primaryKey, string primaryName)
        {
            if (!string.IsNullOrWhiteSpace(rawLayoutXml))
            {
                try
                {
                    var doc = XDocument.Parse(rawLayoutXml);
                    if (doc.Descendants().Any(e => e.Name.LocalName.Equals("row", StringComparison.OrdinalIgnoreCase)))
                        return doc;
                }
                catch { }
            }

            return new XDocument(
                new XElement("grid",
                    new XAttribute("name", "resultset"),
                    new XAttribute("jump", primaryName),
                    new XAttribute("select", "1"),
                    new XAttribute("icon", "1"),
                    new XAttribute("preview", "1"),
                    new XElement("row",
                        new XAttribute("name", "result"),
                        new XAttribute("id", primaryKey),
                        new XElement("cell", new XAttribute("name", primaryName), new XAttribute("width", "250")),
                        new XElement("cell", new XAttribute("name", "createdon"), new XAttribute("width", "125"))
                    )
                )
            );
        }

        public static XDocument ParseOrInitializeFetchXml(string rawFetchXml, string entityName, string primaryKey, string primaryName)
        {
            if (!string.IsNullOrWhiteSpace(rawFetchXml))
            {
                try
                {
                    var doc = XDocument.Parse(rawFetchXml);
                    if (doc.Descendants().Any(e => e.Name.LocalName.Equals("entity", StringComparison.OrdinalIgnoreCase)))
                        return doc;
                }
                catch { }
            }

            return new XDocument(
                new XElement("fetch",
                    new XAttribute("version", "1.0"),
                    new XAttribute("output-format", "xml-platform"),
                    new XAttribute("mapping", "logical"),
                    new XElement("entity",
                        new XAttribute("name", entityName),
                        new XElement("attribute", new XAttribute("name", primaryName)),
                        new XElement("attribute", new XAttribute("name", "createdon")),
                        new XElement("attribute", new XAttribute("name", primaryKey)),
                        new XElement("order", new XAttribute("attribute", primaryName), new XAttribute("descending", "false")),
                        new XElement("filter",
                            new XAttribute("type", "and"),
                            new XElement("condition",
                                new XAttribute("attribute", "statecode"),
                                new XAttribute("operator", "eq"),
                                new XAttribute("value", "0")
                            )
                        )
                    )
                )
            );
        }

        private static int GetDefaultWidthForAttribute(TablePlan table, string colLogical, int? explicitWidth)
        {
            if (explicitWidth.HasValue && explicitWidth.Value >= 25 && explicitWidth.Value <= 800)
                return explicitWidth.Value;

            var attr = FindAttribute(table, colLogical);
            if (attr != null && !string.IsNullOrWhiteSpace(attr.DataType))
            {
                string dt = attr.DataType.Trim().ToLowerInvariant();
                if (dt == "lookup") return 175;
                if (dt == "choice") return 140;
                if (dt == "money" || dt == "datetime" || dt == "dateonly") return 130;
                if (dt == "wholenumber" || dt == "decimal") return 115;
                if (dt == "boolean") return 100;
            }
            return 150;
        }

        /// <summary>
        /// Auto-heals a custom table view if a previous operation accidentally stripped its business columns down to <= 2 columns
        /// while the table has > 3 non-memo custom business attributes in metadata.
        /// </summary>
        private static bool HealWipedCustomTableViewColumnsIfNeeded(XElement rowElem, TablePlan table, string primaryKey, string primaryName)
        {
            if (rowElem == null || table == null || table.Attributes == null) return false;
            string entityName = (table.SchemaName ?? "").ToLowerInvariant().Trim();
            if (!entityName.Contains("_")) return false; // Only auto-heal custom tables

            var currentCells = rowElem.Elements().Where(e => e.Name.LocalName.Equals("cell", StringComparison.OrdinalIgnoreCase)).ToList();
            var businessCells = currentCells
                .Select(c => ((string)c.Attribute("name") ?? "").ToLowerInvariant().Trim())
                .Where(n => !string.IsNullOrEmpty(n) && n != "createdon" && n != primaryKey)
                .ToList();

            var candidateAttrs = table.Attributes
                .Where(a => a != null && !string.IsNullOrWhiteSpace(a.SchemaName) &&
                            !string.Equals(a.DataType, "MultilineText", StringComparison.OrdinalIgnoreCase) &&
                            !string.Equals(a.SchemaName, primaryKey, StringComparison.OrdinalIgnoreCase) &&
                            !string.Equals(a.SchemaName, primaryName, StringComparison.OrdinalIgnoreCase) &&
                            !string.Equals(a.SchemaName, "createdon", StringComparison.OrdinalIgnoreCase))
                .ToList();

            // If view was previously wiped down to <= 2 columns (e.g. just primaryName + 1 column) while table has >= 4 custom columns:
            if (businessCells.Count <= 2 && candidateAttrs.Count >= 4)
            {
                var createdOnCell = currentCells.FirstOrDefault(c =>
                    string.Equals((string)c.Attribute("name"), "createdon", StringComparison.OrdinalIgnoreCase));

                bool healedAny = false;
                foreach (var attr in candidateAttrs.Take(7))
                {
                    string colName = attr.SchemaName.ToLowerInvariant().Trim();
                    bool alreadyInRow = rowElem.Elements().Any(c =>
                        c.Name.LocalName.Equals("cell", StringComparison.OrdinalIgnoreCase) &&
                        string.Equals((string)c.Attribute("name"), colName, StringComparison.OrdinalIgnoreCase));

                    if (!alreadyInRow)
                    {
                        var newCell = new XElement("cell",
                            new XAttribute("name", colName),
                            new XAttribute("width", GetDefaultWidthForAttribute(table, colName, null).ToString()));

                        if (createdOnCell != null)
                            createdOnCell.AddBeforeSelf(newCell);
                        else
                            rowElem.Add(newCell);

                        healedAny = true;
                    }
                }
                return healedAny;
            }
            return false;
        }

        public static bool ApplySurgicalViewLayoutPatch(
            XDocument layoutDoc,
            TablePlan table,
            AtomicOperationContract op,
            string primaryKey,
            string primaryName,
            bool autoHealTruncatedCustomView = true)
        {
            if (layoutDoc == null || op == null) return false;
            var rowElem = layoutDoc.Descendants().FirstOrDefault(e => e.Name.LocalName.Equals("row", StringComparison.OrdinalIgnoreCase));
            if (rowElem == null) return false;

            string action = (op.Op ?? "").Trim().ToLowerInvariant();
            bool modified = false;

            // Auto-heal if the view was previously wiped and this is not an explicit strict replacement or removal
            if (autoHealTruncatedCustomView &&
                action != "view_replace_all_columns_strict" &&
                action != "view_remove_column" &&
                action != "remove_view_column" &&
                (action.Contains("view") || op.ColumnPosition.HasValue))
            {
                if (HealWipedCustomTableViewColumnsIfNeeded(rowElem, table, primaryKey, primaryName))
                {
                    modified = true;
                }
            }

            // 1. INSERT OR MOVE COLUMN AT 1-BASED POSITION (Preserves all other columns!)
            if (action == "view_insert_or_move_column_at_position" ||
                action == "move_view_column" ||
                ((action == "add_view_column" || action == "view_add_column" || action == "reorder_view_columns" || action == "update_view_columns") && op.ColumnPosition.HasValue))
            {
                string rawCol = !string.IsNullOrWhiteSpace(op.Target)
                    ? op.Target
                    : (op.Fields != null && op.Fields.Count > 0 ? op.Fields[0] : null);
                string colLogical = ResolveFieldLogicalName(table, rawCol);
                if (string.IsNullOrWhiteSpace(colLogical)) return modified;

                int pos1Based = op.ColumnPosition.HasValue && op.ColumnPosition.Value > 0 ? op.ColumnPosition.Value : 2;
                int targetIndex = pos1Based - 1;

                var existingCell = rowElem.Elements().FirstOrDefault(e =>
                    e.Name.LocalName.Equals("cell", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals((string)e.Attribute("name"), colLogical, StringComparison.OrdinalIgnoreCase));

                int width = GetDefaultWidthForAttribute(table, colLogical, op.Width);
                if (existingCell != null)
                {
                    int parsedW;
                    if (!op.Width.HasValue && int.TryParse((string)existingCell.Attribute("width"), out parsedW) && parsedW > 0)
                        width = parsedW;
                    existingCell.Remove();
                }

                var cellToInsert = new XElement("cell",
                    new XAttribute("name", colLogical),
                    new XAttribute("width", width.ToString()));

                var remainingCells = rowElem.Elements().Where(e => e.Name.LocalName.Equals("cell", StringComparison.OrdinalIgnoreCase)).ToList();
                if (targetIndex <= 0 || remainingCells.Count == 0)
                {
                    if (remainingCells.Count > 0)
                        remainingCells[0].AddBeforeSelf(cellToInsert);
                    else
                        rowElem.Add(cellToInsert);
                }
                else if (targetIndex >= remainingCells.Count)
                {
                    rowElem.Add(cellToInsert);
                }
                else
                {
                    remainingCells[targetIndex].AddBeforeSelf(cellToInsert);
                }

                return true;
            }

            // 2. MOVE / INSERT COLUMN BEFORE OR AFTER A REFERENCE COLUMN
            if (action == "view_move_column_before" || action == "view_move_column_after")
            {
                string colLogical = ResolveFieldLogicalName(table, op.Target);
                string refLogical = ResolveFieldLogicalName(table, !string.IsNullOrWhiteSpace(op.ReferenceColumn) ? op.ReferenceColumn : op.TriggerField);
                if (string.IsNullOrWhiteSpace(colLogical) || string.IsNullOrWhiteSpace(refLogical)) return modified;

                var existingCell = rowElem.Elements().FirstOrDefault(e =>
                    e.Name.LocalName.Equals("cell", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals((string)e.Attribute("name"), colLogical, StringComparison.OrdinalIgnoreCase));

                int width = GetDefaultWidthForAttribute(table, colLogical, op.Width);
                if (existingCell != null)
                {
                    int parsedW;
                    if (!op.Width.HasValue && int.TryParse((string)existingCell.Attribute("width"), out parsedW) && parsedW > 0)
                        width = parsedW;
                    existingCell.Remove();
                }

                var newCell = new XElement("cell",
                    new XAttribute("name", colLogical),
                    new XAttribute("width", width.ToString()));

                var refCell = rowElem.Elements().FirstOrDefault(e =>
                    e.Name.LocalName.Equals("cell", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals((string)e.Attribute("name"), refLogical, StringComparison.OrdinalIgnoreCase));

                if (refCell != null)
                {
                    if (action == "view_move_column_before")
                        refCell.AddBeforeSelf(newCell);
                    else
                        refCell.AddAfterSelf(newCell);
                }
                else
                {
                    rowElem.Add(newCell);
                }
                return true;
            }

            // 3. ADD COLUMN(S) SURGICALLY (Without wiping existing columns!)
            if (action == "view_add_column" || action == "add_view_column")
            {
                var colsToAdd = new List<string>();
                if (!string.IsNullOrWhiteSpace(op.Target)) colsToAdd.Add(ResolveFieldLogicalName(table, op.Target));
                if (op.Fields != null)
                {
                    foreach (var f in op.Fields)
                    {
                        string rf = ResolveFieldLogicalName(table, f);
                        if (!string.IsNullOrWhiteSpace(rf) && !colsToAdd.Contains(rf))
                            colsToAdd.Add(rf);
                    }
                }

                var createdOnCell = rowElem.Elements().FirstOrDefault(e =>
                    e.Name.LocalName.Equals("cell", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals((string)e.Attribute("name"), "createdon", StringComparison.OrdinalIgnoreCase));

                foreach (var col in colsToAdd)
                {
                    var existing = rowElem.Elements().FirstOrDefault(e =>
                        e.Name.LocalName.Equals("cell", StringComparison.OrdinalIgnoreCase) &&
                        string.Equals((string)e.Attribute("name"), col, StringComparison.OrdinalIgnoreCase));

                    if (existing == null)
                    {
                        var cell = new XElement("cell",
                            new XAttribute("name", col),
                            new XAttribute("width", GetDefaultWidthForAttribute(table, col, op.Width).ToString()));

                        if (createdOnCell != null)
                            createdOnCell.AddBeforeSelf(cell);
                        else
                            rowElem.Add(cell);

                        modified = true;
                    }
                    else if (op.Width.HasValue)
                    {
                        existing.SetAttributeValue("width", op.Width.Value.ToString());
                        modified = true;
                    }
                }
                return modified;
            }

            // 4. REMOVE COLUMN(S) SURGICALLY
            if (action == "view_remove_column" || action == "remove_view_column")
            {
                var colsToRemove = new List<string>();
                if (!string.IsNullOrWhiteSpace(op.Target)) colsToRemove.Add(ResolveFieldLogicalName(table, op.Target));
                if (op.Fields != null)
                {
                    foreach (var f in op.Fields)
                    {
                        string rf = ResolveFieldLogicalName(table, f);
                        if (!string.IsNullOrWhiteSpace(rf)) colsToRemove.Add(rf);
                    }
                }

                foreach (var col in colsToRemove)
                {
                    var cells = rowElem.Elements().Where(e =>
                        e.Name.LocalName.Equals("cell", StringComparison.OrdinalIgnoreCase) &&
                        string.Equals((string)e.Attribute("name"), col, StringComparison.OrdinalIgnoreCase)).ToList();
                    foreach (var c in cells)
                    {
                        c.Remove();
                        modified = true;
                    }
                }
                return modified;
            }

            // 5. SET COLUMN WIDTH
            if (action == "view_set_column_width")
            {
                string colLogical = ResolveFieldLogicalName(table, op.Target);
                int width = op.Width.HasValue && op.Width.Value > 0 ? op.Width.Value : 180;
                var cell = rowElem.Elements().FirstOrDefault(e =>
                    e.Name.LocalName.Equals("cell", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals((string)e.Attribute("name"), colLogical, StringComparison.OrdinalIgnoreCase));
                if (cell != null)
                {
                    cell.SetAttributeValue("width", width.ToString());
                    return true;
                }
                return modified;
            }

            // 6. SWAP TWO COLUMNS
            if (action == "view_swap_columns")
            {
                string colA = ResolveFieldLogicalName(table, op.Target);
                string colB = ResolveFieldLogicalName(table, !string.IsNullOrWhiteSpace(op.ReferenceColumn) ? op.ReferenceColumn : op.TriggerField);
                if ((string.IsNullOrWhiteSpace(colA) || string.IsNullOrWhiteSpace(colB)) && op.Fields != null && op.Fields.Count >= 2)
                {
                    colA = ResolveFieldLogicalName(table, op.Fields[0]);
                    colB = ResolveFieldLogicalName(table, op.Fields[1]);
                }

                var cellA = rowElem.Elements().FirstOrDefault(e =>
                    e.Name.LocalName.Equals("cell", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals((string)e.Attribute("name"), colA, StringComparison.OrdinalIgnoreCase));
                var cellB = rowElem.Elements().FirstOrDefault(e =>
                    e.Name.LocalName.Equals("cell", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals((string)e.Attribute("name"), colB, StringComparison.OrdinalIgnoreCase));

                if (cellA != null && cellB != null && cellA != cellB)
                {
                    var cloneA = new XElement(cellA);
                    var cloneB = new XElement(cellB);
                    cellA.ReplaceWith(cloneB);
                    cellB.ReplaceWith(cloneA);
                    return true;
                }
                return modified;
            }

            // 7. REORDER COLUMNS WHILE PRESERVING ALL REMAINING EXISTING COLUMNS!
            if (action == "view_reorder_columns_preserving_rest" || action == "reorder_view_columns" || action == "update_view_columns")
            {
                if (op.Fields == null || op.Fields.Count == 0) return modified;

                var existingMap = new Dictionary<string, XElement>(StringComparer.OrdinalIgnoreCase);
                var existingOrder = new List<string>();
                foreach (var c in rowElem.Elements().Where(e => e.Name.LocalName.Equals("cell", StringComparison.OrdinalIgnoreCase)))
                {
                    string cn = ((string)c.Attribute("name") ?? "").ToLowerInvariant().Trim();
                    if (!string.IsNullOrEmpty(cn) && !existingMap.ContainsKey(cn))
                    {
                        existingMap[cn] = new XElement(c);
                        existingOrder.Add(cn);
                    }
                }

                var desiredOrder = new List<string>();
                foreach (var f in op.Fields)
                {
                    string rf = ResolveFieldLogicalName(table, f);
                    if (!string.IsNullOrWhiteSpace(rf) && !desiredOrder.Contains(rf, StringComparer.OrdinalIgnoreCase))
                        desiredOrder.Add(rf);
                }

                // If the AI passed a single column or didn't include the primary name column at index 0,
                // keep primaryName at index 0 unless desiredOrder already contains primaryName at another position!
                if (!desiredOrder.Contains(primaryName, StringComparer.OrdinalIgnoreCase) && existingMap.ContainsKey(primaryName))
                {
                    desiredOrder.Insert(0, primaryName);
                }

                // Append all remaining existing columns (except createdon which stays at the end) so NOTHING is wiped!
                foreach (var oldCol in existingOrder)
                {
                    if (oldCol == "createdon") continue;
                    if (!desiredOrder.Contains(oldCol, StringComparer.OrdinalIgnoreCase))
                        desiredOrder.Add(oldCol);
                }

                if (existingMap.ContainsKey("createdon") && !desiredOrder.Contains("createdon", StringComparer.OrdinalIgnoreCase))
                {
                    desiredOrder.Add("createdon");
                }

                rowElem.Elements().Where(e => e.Name.LocalName.Equals("cell", StringComparison.OrdinalIgnoreCase)).Remove();
                foreach (var col in desiredOrder)
                {
                    if (existingMap.ContainsKey(col))
                    {
                        rowElem.Add(existingMap[col]);
                    }
                    else
                    {
                        rowElem.Add(new XElement("cell",
                            new XAttribute("name", col),
                            new XAttribute("width", GetDefaultWidthForAttribute(table, col, null).ToString())));
                    }
                }
                return true;
            }

            // 8. STRICT REPLACE ALL COLUMNS (Only when user explicitly asks to wipe other columns)
            if (action == "view_replace_all_columns_strict")
            {
                if (op.Fields == null || op.Fields.Count == 0) return modified;
                rowElem.Elements().Where(e => e.Name.LocalName.Equals("cell", StringComparison.OrdinalIgnoreCase)).Remove();
                var added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                foreach (var f in op.Fields)
                {
                    string rf = ResolveFieldLogicalName(table, f);
                    if (!string.IsNullOrWhiteSpace(rf) && !added.Contains(rf))
                    {
                        rowElem.Add(new XElement("cell",
                            new XAttribute("name", rf),
                            new XAttribute("width", GetDefaultWidthForAttribute(table, rf, null).ToString())));
                        added.Add(rf);
                    }
                }
                return true;
            }

            // 9. RESTORE DEFAULT BUSINESS COLUMNS
            if (action == "view_restore_default_business_columns")
            {
                if (table != null && table.Attributes != null)
                {
                    var createdOnCell = rowElem.Elements().FirstOrDefault(e =>
                        e.Name.LocalName.Equals("cell", StringComparison.OrdinalIgnoreCase) &&
                        string.Equals((string)e.Attribute("name"), "createdon", StringComparison.OrdinalIgnoreCase));

                    foreach (var attr in table.Attributes)
                    {
                        if (attr == null || string.IsNullOrWhiteSpace(attr.SchemaName)) continue;
                        if (string.Equals(attr.DataType, "MultilineText", StringComparison.OrdinalIgnoreCase)) continue;
                        string col = attr.SchemaName.ToLowerInvariant().Trim();
                        if (col == primaryKey || col == "createdon") continue;

                        bool exists = rowElem.Elements().Any(e =>
                            e.Name.LocalName.Equals("cell", StringComparison.OrdinalIgnoreCase) &&
                            string.Equals((string)e.Attribute("name"), col, StringComparison.OrdinalIgnoreCase));

                        if (!exists)
                        {
                            var cell = new XElement("cell",
                                new XAttribute("name", col),
                                new XAttribute("width", GetDefaultWidthForAttribute(table, col, null).ToString()));
                            if (createdOnCell != null)
                                createdOnCell.AddBeforeSelf(cell);
                            else
                                rowElem.Add(cell);
                            modified = true;
                        }
                    }
                }
                return modified;
            }

            return modified;
        }

        public static void EnsureViewFetchAttributes(XDocument layoutDoc, XDocument fetchDoc, string primaryKey)
        {
            if (layoutDoc == null || fetchDoc == null) return;
            var entityElem = fetchDoc.Descendants().FirstOrDefault(e => e.Name.LocalName.Equals("entity", StringComparison.OrdinalIgnoreCase));
            if (entityElem == null) return;

            var existingFetchAttrs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in entityElem.Elements().Where(e => e.Name.LocalName.Equals("attribute", StringComparison.OrdinalIgnoreCase)))
            {
                string an = (string)a.Attribute("name");
                if (!string.IsNullOrWhiteSpace(an)) existingFetchAttrs.Add(an.Trim());
            }

            var layoutCols = layoutDoc.Descendants()
                .Where(e => e.Name.LocalName.Equals("cell", StringComparison.OrdinalIgnoreCase))
                .Select(c => ((string)c.Attribute("name") ?? "").ToLowerInvariant().Trim())
                .Where(n => !string.IsNullOrEmpty(n) && !n.Contains("."))
                .ToList();

            if (!string.IsNullOrWhiteSpace(primaryKey) && !layoutCols.Contains(primaryKey, StringComparer.OrdinalIgnoreCase))
            {
                layoutCols.Add(primaryKey.ToLowerInvariant().Trim());
            }

            var firstNonAttr = entityElem.Elements().FirstOrDefault(e => !e.Name.LocalName.Equals("attribute", StringComparison.OrdinalIgnoreCase));
            foreach (var col in layoutCols)
            {
                if (!existingFetchAttrs.Contains(col))
                {
                    var attrElem = new XElement("attribute", new XAttribute("name", col));
                    if (firstNonAttr != null)
                        firstNonAttr.AddBeforeSelf(attrElem);
                    else
                        entityElem.Add(attrElem);
                    existingFetchAttrs.Add(col);
                }
            }
        }

        public static bool ApplySurgicalViewFetchXmlPatch(
            XDocument fetchDoc,
            XDocument layoutDoc,
            TablePlan table,
            AtomicOperationContract op,
            string primaryKey,
            string primaryName,
            Func<string, string, string> optionValueResolver = null)
        {
            if (fetchDoc == null || op == null) return false;
            var entityElem = fetchDoc.Descendants().FirstOrDefault(e => e.Name.LocalName.Equals("entity", StringComparison.OrdinalIgnoreCase));
            if (entityElem == null) return false;

            string action = (op.Op ?? "").Trim().ToLowerInvariant();
            bool modified = false;

            // --- SORTING OPERATIONS ---
            if (action == "view_set_primary_sort" ||
                (action == "set_view_sort_and_filter" && (!string.IsNullOrWhiteSpace(op.SortAttribute) || op.SortDescending.HasValue)))
            {
                string sortCol = ResolveFieldLogicalName(table, !string.IsNullOrWhiteSpace(op.SortAttribute) ? op.SortAttribute : op.Target);
                if (!string.IsNullOrWhiteSpace(sortCol))
                {
                    bool desc = op.SortDescending.HasValue && op.SortDescending.Value;
                    entityElem.Elements().Where(e => e.Name.LocalName.Equals("order", StringComparison.OrdinalIgnoreCase)).Remove();
                    entityElem.Add(new XElement("order",
                        new XAttribute("attribute", sortCol),
                        new XAttribute("descending", desc ? "true" : "false")));
                    modified = true;
                }
            }
            else if (action == "view_add_secondary_sort")
            {
                string sortCol = ResolveFieldLogicalName(table, !string.IsNullOrWhiteSpace(op.SortAttribute) ? op.SortAttribute : op.Target);
                if (!string.IsNullOrWhiteSpace(sortCol))
                {
                    bool desc = op.SortDescending.HasValue && op.SortDescending.Value;
                    var existingOrder = entityElem.Elements().FirstOrDefault(e =>
                        e.Name.LocalName.Equals("order", StringComparison.OrdinalIgnoreCase) &&
                        string.Equals((string)e.Attribute("attribute"), sortCol, StringComparison.OrdinalIgnoreCase));
                    if (existingOrder != null) existingOrder.Remove();
                    entityElem.Add(new XElement("order",
                        new XAttribute("attribute", sortCol),
                        new XAttribute("descending", desc ? "true" : "false")));
                    modified = true;
                }
            }
            else if (action == "view_clear_sorts")
            {
                entityElem.Elements().Where(e => e.Name.LocalName.Equals("order", StringComparison.OrdinalIgnoreCase)).Remove();
                entityElem.Add(new XElement("order",
                    new XAttribute("attribute", primaryName),
                    new XAttribute("descending", "false")));
                return true;
            }

            // Ensure root <filter type="and"> container exists for filter operations
            XElement rootFilter = entityElem.Elements().FirstOrDefault(e => e.Name.LocalName.Equals("filter", StringComparison.OrdinalIgnoreCase));

            // --- CLEAR / REMOVE FILTER OPERATIONS ---
            if (action == "view_clear_all_custom_filters")
            {
                entityElem.Elements().Where(e => e.Name.LocalName.Equals("filter", StringComparison.OrdinalIgnoreCase)).Remove();
                entityElem.Add(new XElement("filter",
                    new XAttribute("type", "and"),
                    new XElement("condition",
                        new XAttribute("attribute", "statecode"),
                        new XAttribute("operator", "eq"),
                        new XAttribute("value", "0"))));
                return true;
            }

            if (action == "view_remove_filter_on_field")
            {
                string targetCol = ResolveFieldLogicalName(table, op.Target);
                if (!string.IsNullOrWhiteSpace(targetCol))
                {
                    var conds = entityElem.Descendants()
                        .Where(e => e.Name.LocalName.Equals("condition", StringComparison.OrdinalIgnoreCase) &&
                                    string.Equals((string)e.Attribute("attribute"), targetCol, StringComparison.OrdinalIgnoreCase))
                        .ToList();
                    foreach (var c in conds)
                    {
                        c.Remove();
                        modified = true;
                    }
                }
                return modified;
            }

            // --- RAW FILTER XML SNIPPET ---
            if (!string.IsNullOrWhiteSpace(op.FilterXml))
            {
                try
                {
                    var snippet = XElement.Parse(op.FilterXml.Trim());
                    if (rootFilter == null)
                    {
                        rootFilter = new XElement("filter", new XAttribute("type", "and"));
                        entityElem.Add(rootFilter);
                    }
                    if (snippet.Name.LocalName.Equals("filter", StringComparison.OrdinalIgnoreCase))
                    {
                        string fType = (string)snippet.Attribute("type") ?? "and";
                        if (string.Equals(fType, "or", StringComparison.OrdinalIgnoreCase))
                        {
                            rootFilter.Add(snippet);
                        }
                        else
                        {
                            foreach (var child in snippet.Elements())
                                rootFilter.Add(new XElement(child));
                        }
                    }
                    else if (snippet.Name.LocalName.Equals("condition", StringComparison.OrdinalIgnoreCase))
                    {
                        rootFilter.Add(snippet);
                    }
                    modified = true;
                }
                catch { }
            }

            // --- STRUCTURED FILTER OPERATIONS ---
            bool isFilterOp =
                action == "view_add_filter_condition" ||
                action == "view_add_text_filter" ||
                action == "view_add_numeric_range_filter" ||
                action == "view_add_date_range_filter" ||
                action == "view_add_relative_date_filter" ||
                action == "view_add_in_values_filter" ||
                action == "view_add_null_check_filter" ||
                action == "view_add_or_filter_group" ||
                (action == "set_view_sort_and_filter" &&
                 (!string.IsNullOrWhiteSpace(op.FilterOperator) || !string.IsNullOrWhiteSpace(op.FilterValue) ||
                  !string.IsNullOrWhiteSpace(op.StartDate) || !string.IsNullOrWhiteSpace(op.EndDate) ||
                  op.MinValue.HasValue || op.MaxValue.HasValue ||
                  (op.Conditions != null && op.Conditions.Count > 0)));

            if (!isFilterOp) return modified;

            if (rootFilter == null)
            {
                rootFilter = new XElement("filter", new XAttribute("type", "and"));
                entityElem.Add(rootFilter);
            }

            XElement targetFilterGroup = rootFilter;
            if (action == "view_add_or_filter_group" || string.Equals(op.LogicalGroup, "or", StringComparison.OrdinalIgnoreCase))
            {
                targetFilterGroup = new XElement("filter", new XAttribute("type", "or"));
                rootFilter.Add(targetFilterGroup);
            }

            // Process explicit list of conditions if provided
            if (op.Conditions != null && op.Conditions.Count > 0)
            {
                foreach (var cond in op.Conditions)
                {
                    if (cond == null || string.IsNullOrWhiteSpace(cond.Attribute)) continue;
                    string col = ResolveFieldLogicalName(table, cond.Attribute);
                    if (AddStructuredConditionsToFilter(targetFilterGroup, table, col, cond.Operator, cond.Value, cond.Values, cond.MinValue, cond.MaxValue, cond.StartDate, cond.EndDate, optionValueResolver))
                    {
                        modified = true;
                    }
                }
            }

            // Process primary single-target filter parameters on op
            string primaryFilterCol = !string.IsNullOrWhiteSpace(op.Target)
                ? ResolveFieldLogicalName(table, op.Target)
                : (!string.IsNullOrWhiteSpace(op.TriggerField) ? ResolveFieldLogicalName(table, op.TriggerField) : null);

            if (!string.IsNullOrWhiteSpace(primaryFilterCol))
            {
                string rawOp = !string.IsNullOrWhiteSpace(op.FilterOperator) ? op.FilterOperator : op.OperatorType;
                if (action == "view_add_null_check_filter" && string.IsNullOrWhiteSpace(rawOp)) rawOp = "not-null";
                if (action == "view_add_in_values_filter") rawOp = "in";

                var listVals = (op.Options != null && op.Options.Count > 0)
                    ? op.Options
                    : (op.TriggerValues != null && op.TriggerValues.Count > 0 ? op.TriggerValues : null);

                if (AddStructuredConditionsToFilter(
                    targetFilterGroup,
                    table,
                    primaryFilterCol,
                    rawOp,
                    op.FilterValue,
                    listVals,
                    op.MinValue,
                    op.MaxValue,
                    op.StartDate,
                    op.EndDate,
                    optionValueResolver))
                {
                    modified = true;
                }
            }

            return modified;
        }

        private static bool AddStructuredConditionsToFilter(
            XElement filterContainer,
            TablePlan table,
            string colLogical,
            string rawOperator,
            string rawValue,
            List<string> multiValues,
            decimal? minValue,
            decimal? maxValue,
            string startDate,
            string endDate,
            Func<string, string, string> optionValueResolver)
        {
            if (filterContainer == null || string.IsNullOrWhiteSpace(colLogical)) return false;
            bool added = false;

            // Remove any previous conflicting condition on the exact same column if inside an 'and' group
            string groupType = (string)filterContainer.Attribute("type") ?? "and";

            // 1. Date Range (StartDate & EndDate)
            if (!string.IsNullOrWhiteSpace(startDate))
            {
                filterContainer.Add(new XElement("condition",
                    new XAttribute("attribute", colLogical),
                    new XAttribute("operator", "on-or-after"),
                    new XAttribute("value", NormalizeDateValue(startDate))));
                added = true;
            }
            if (!string.IsNullOrWhiteSpace(endDate))
            {
                filterContainer.Add(new XElement("condition",
                    new XAttribute("attribute", colLogical),
                    new XAttribute("operator", "on-or-before"),
                    new XAttribute("value", NormalizeDateValue(endDate))));
                added = true;
            }

            // 2. Numeric / Money Range (MinValue & MaxValue)
            if (minValue.HasValue)
            {
                string minOp = string.Equals(rawOperator, "gt", StringComparison.OrdinalIgnoreCase) ||
                               string.Equals(rawOperator, "greater_than", StringComparison.OrdinalIgnoreCase)
                    ? "gt" : "ge";
                filterContainer.Add(new XElement("condition",
                    new XAttribute("attribute", colLogical),
                    new XAttribute("operator", minOp),
                    new XAttribute("value", minValue.Value.ToString(CultureInfo.InvariantCulture))));
                added = true;
            }
            if (maxValue.HasValue)
            {
                string maxOp = string.Equals(rawOperator, "lt", StringComparison.OrdinalIgnoreCase) ||
                               string.Equals(rawOperator, "less_than", StringComparison.OrdinalIgnoreCase)
                    ? "lt" : "le";
                filterContainer.Add(new XElement("condition",
                    new XAttribute("attribute", colLogical),
                    new XAttribute("operator", maxOp),
                    new XAttribute("value", maxValue.Value.ToString(CultureInfo.InvariantCulture))));
                added = true;
            }

            if (added && string.IsNullOrWhiteSpace(rawValue) && (multiValues == null || multiValues.Count == 0))
            {
                return true;
            }

            string opClean = NormalizeFetchOperator(rawOperator);

            // 3. Value-less operators (null, not-null, today, yesterday, tomorrow, this-week, this-month, this-year, etc.)
            if (IsValuelessFetchOperator(opClean))
            {
                filterContainer.Add(new XElement("condition",
                    new XAttribute("attribute", colLogical),
                    new XAttribute("operator", opClean)));
                return true;
            }

            // 4. Multi-value 'in' / 'not-in' operator
            if ((opClean == "in" || opClean == "not-in") || (multiValues != null && multiValues.Count > 1))
            {
                var vals = new List<string>();
                if (multiValues != null && multiValues.Count > 0) vals.AddRange(multiValues);
                else if (!string.IsNullOrWhiteSpace(rawValue))
                    vals.AddRange(rawValue.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()));

                if (vals.Count > 0)
                {
                    var condElem = new XElement("condition",
                        new XAttribute("attribute", colLogical),
                        new XAttribute("operator", opClean == "not-in" ? "not-in" : "in"));
                    foreach (var v in vals)
                    {
                        string resolved = ResolveFilterValueForColumn(table, colLogical, v, optionValueResolver);
                        condElem.Add(new XElement("value", resolved));
                    }
                    filterContainer.Add(condElem);
                    return true;
                }
            }

            // 5. Single value operator
            string singleVal = !string.IsNullOrWhiteSpace(rawValue)
                ? rawValue.Trim()
                : (multiValues != null && multiValues.Count == 1 ? multiValues[0].Trim() : null);

            if (!string.IsNullOrWhiteSpace(singleVal))
            {
                string resolvedVal = ResolveFilterValueForColumn(table, colLogical, singleVal, optionValueResolver);
                string finalOp = opClean;

                if (rawOperator != null)
                {
                    string ro = rawOperator.Trim().ToLowerInvariant();
                    if (ro == "contains" || ro == "like")
                    {
                        finalOp = "like";
                        if (!resolvedVal.StartsWith("%")) resolvedVal = "%" + resolvedVal;
                        if (!resolvedVal.EndsWith("%")) resolvedVal = resolvedVal + "%";
                    }
                    else if (ro == "not_contains" || ro == "not-like")
                    {
                        finalOp = "not-like";
                        if (!resolvedVal.StartsWith("%")) resolvedVal = "%" + resolvedVal;
                        if (!resolvedVal.EndsWith("%")) resolvedVal = resolvedVal + "%";
                    }
                    else if (ro == "begins_with" || ro == "begins-with" || ro == "startswith" || ro == "starts_with")
                    {
                        finalOp = "begins-with";
                    }
                    else if (ro == "ends_with" || ro == "ends-with" || ro == "endswith")
                    {
                        finalOp = "ends-with";
                    }
                }

                if (finalOp == "on" || finalOp == "on-or-after" || finalOp == "on-or-before")
                {
                    resolvedVal = NormalizeDateValue(resolvedVal);
                }

                filterContainer.Add(new XElement("condition",
                    new XAttribute("attribute", colLogical),
                    new XAttribute("operator", finalOp),
                    new XAttribute("value", resolvedVal)));
                return true;
            }

            return added;
        }

        private static string ResolveFilterValueForColumn(
            TablePlan table,
            string colLogical,
            string rawValue,
            Func<string, string, string> optionValueResolver)
        {
            if (string.IsNullOrWhiteSpace(rawValue)) return string.Empty;
            string clean = rawValue.Trim();

            var attr = FindAttribute(table, colLogical);
            if (attr != null && string.Equals(attr.DataType, "Boolean", StringComparison.OrdinalIgnoreCase))
            {
                if (clean.Equals("true", StringComparison.OrdinalIgnoreCase) ||
                    clean.Equals("yes", StringComparison.OrdinalIgnoreCase) ||
                    clean.Equals("oui", StringComparison.OrdinalIgnoreCase) ||
                    clean == "1")
                    return "1";
                if (clean.Equals("false", StringComparison.OrdinalIgnoreCase) ||
                    clean.Equals("no", StringComparison.OrdinalIgnoreCase) ||
                    clean.Equals("non", StringComparison.OrdinalIgnoreCase) ||
                    clean == "0")
                    return "0";
            }

            if (optionValueResolver != null)
            {
                string resolved = optionValueResolver(colLogical, clean);
                if (!string.IsNullOrWhiteSpace(resolved))
                    return resolved;
            }

            // Offline fallback for Choice options if ChoiceOptions are known on AttributePlan (100000000 + index)
            int dummyInt;
            if (attr != null && string.Equals(attr.DataType, "Choice", StringComparison.OrdinalIgnoreCase) &&
                !int.TryParse(clean, out dummyInt) && attr.ChoiceOptions != null && attr.ChoiceOptions.Count > 0)
            {
                for (int i = 0; i < attr.ChoiceOptions.Count; i++)
                {
                    if (string.Equals(attr.ChoiceOptions[i].Trim(), clean, StringComparison.OrdinalIgnoreCase) ||
                        DiffEngine.NormalizeForMatching(attr.ChoiceOptions[i]) == DiffEngine.NormalizeForMatching(clean))
                    {
                        return (100000000 + i).ToString();
                    }
                }
            }

            return clean;
        }

        private static string NormalizeDateValue(string input)
        {
            if (string.IsNullOrWhiteSpace(input)) return DateTime.UtcNow.ToString("yyyy-MM-dd");
            DateTime dt;
            if (DateTime.TryParse(input.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.None, out dt) ||
                DateTime.TryParse(input.Trim(), out dt))
            {
                return dt.ToString("yyyy-MM-dd");
            }
            return input.Trim();
        }

        private static string NormalizeFetchOperator(string rawOp)
        {
            if (string.IsNullOrWhiteSpace(rawOp)) return "eq";
            string s = rawOp.Trim().ToLowerInvariant().Replace("_", "-");
            if (s == "equals" || s == "==" || s == "=") return "eq";
            if (s == "not-equals" || s == "!=" || s == "<>") return "ne";
            if (s == "greater-than" || s == ">") return "gt";
            if (s == "greater-or-equal" || s == "greater-than-or-equal" || s == ">=") return "ge";
            if (s == "less-than" || s == "<") return "lt";
            if (s == "less-or-equal" || s == "less-than-or-equal" || s == "<=") return "le";
            if (s == "contains") return "like";
            if (s == "not-contains") return "not-like";
            if (s == "is-null" || s == "empty") return "null";
            if (s == "is-not-null" || s == "not-empty" || s == "filled") return "not-null";
            if (s == "after" || s == "from" || s == "start" || s == "starts-at") return "on-or-after";
            if (s == "before" || s == "to" || s == "end" || s == "ends-at") return "on-or-before";
            return s;
        }

        private static bool IsValuelessFetchOperator(string fetchOp)
        {
            return fetchOp == "null" || fetchOp == "not-null" ||
                   fetchOp == "today" || fetchOp == "yesterday" || fetchOp == "tomorrow" ||
                   fetchOp == "this-week" || fetchOp == "last-week" || fetchOp == "next-week" ||
                   fetchOp == "this-month" || fetchOp == "last-month" || fetchOp == "next-month" ||
                   fetchOp == "this-year" || fetchOp == "last-year" || fetchOp == "next-year";
        }

        // =========================================================================================
        // FULL COMPOSITE BUSINESS RULE & PROCESS ENGINE (CREATE, MODIFY, UPDATE, DELETE, INTROSPECT)
        // Supports IF [AND/OR Conditions] THEN [Show/Hide Field/Section/Tab, Lock/Unlock, Require/Optional,
        // Set Value, Clear Value, Calculate Formula, Filter Options, Show/Clear Error/Banner] ELSE [Auto-Reverse / Custom]
        // =========================================================================================

        public static string SynthesizeBusinessRuleJs(
            TablePlan table,
            AtomicOperationContract rawOp,
            out string functionName,
            out List<string> triggerFields,
            out BusinessRulePlan rulePlan)
        {
            triggerFields = new List<string>();
            var op = NormalizeToBusinessRuleContract(table, rawOp);

            string rawRuleId = !string.IsNullOrWhiteSpace(op.RuleId)
                ? op.RuleId.Trim()
                : (!string.IsNullOrWhiteSpace(op.FunctionName) ? op.FunctionName.Trim() : null);

            if (string.IsNullOrWhiteSpace(rawRuleId))
            {
                string firstTrigger = (op.RuleConditions != null && op.RuleConditions.Count > 0 && !string.IsNullOrWhiteSpace(op.RuleConditions[0].Field))
                    ? SanitizeIdentifier(op.RuleConditions[0].Field)
                    : "always";
                string firstTarget = (op.ThenActions != null && op.ThenActions.Count > 0 && !string.IsNullOrWhiteSpace(op.ThenActions[0].Target))
                    ? SanitizeIdentifier(op.ThenActions[0].Target)
                    : "rule";
                rawRuleId = string.Format("br_{0}_on_{1}", firstTarget, firstTrigger);
            }
            if (!rawRuleId.StartsWith("br_", StringComparison.OrdinalIgnoreCase) &&
                !rawRuleId.StartsWith("rule_", StringComparison.OrdinalIgnoreCase))
            {
                rawRuleId = "br_" + SanitizeIdentifier(rawRuleId);
            }

            functionName = SanitizeIdentifier(rawRuleId);
            string ruleDisplayName = !string.IsNullOrWhiteSpace(op.RuleName)
                ? op.RuleName.Trim()
                : (!string.IsNullOrWhiteSpace(op.DisplayName) ? op.DisplayName.Trim() : functionName);

            string logicalOp = (!string.IsNullOrWhiteSpace(op.LogicalGroup) &&
                                op.LogicalGroup.Trim().Equals("or", StringComparison.OrdinalIgnoreCase))
                ? "or"
                : "and";

            // Collect all trigger fields from conditions and formula placeholders
            if (op.RuleConditions != null)
            {
                foreach (var cond in op.RuleConditions)
                {
                    if (cond == null || string.IsNullOrWhiteSpace(cond.Field)) continue;
                    string resolvedField = ResolveFieldLogicalName(table, cond.Field);
                    cond.Field = resolvedField;
                    if (!string.IsNullOrWhiteSpace(resolvedField) && !triggerFields.Contains(resolvedField, StringComparer.OrdinalIgnoreCase))
                    {
                        triggerFields.Add(resolvedField);
                    }
                }
            }

            // Resolve targets and extract formula trigger fields in ThenActions and ElseActions
            var allActions = new List<BusinessRuleActionContract>();
            if (op.ThenActions != null) allActions.AddRange(op.ThenActions);
            if (op.ElseActions != null) allActions.AddRange(op.ElseActions);

            foreach (var act in allActions)
            {
                if (act == null) continue;
                string aType = (act.ActionType ?? "").Trim().ToLowerInvariant();
                bool isSectionOrTab = aType.Contains("section") || aType.Contains("tab");
                if (!isSectionOrTab)
                {
                    if (!string.IsNullOrWhiteSpace(act.Target))
                        act.Target = ResolveFieldLogicalName(table, act.Target);
                    if (act.Targets != null && act.Targets.Count > 0)
                    {
                        act.Targets = act.Targets
                            .Select(t => ResolveFieldLogicalName(table, t))
                            .Where(t => !string.IsNullOrWhiteSpace(t))
                            .ToList();
                    }
                }

                if (!string.IsNullOrWhiteSpace(act.Formula))
                {
                    foreach (Match m in Regex.Matches(act.Formula, @"\{([a-zA-Z0-9_]+)\}"))
                    {
                        string fRef = ResolveFieldLogicalName(table, m.Groups[1].Value);
                        if (!string.IsNullOrWhiteSpace(fRef) && !triggerFields.Contains(fRef, StringComparer.OrdinalIgnoreCase))
                        {
                            triggerFields.Add(fRef);
                        }
                    }
                }
            }

            // Auto-synthesize inverse ElseActions for any reversible ThenActions not already covered in ElseActions
            var effectiveElseActions = SynthesizeAutoReverseElseActions(op.ThenActions, op.ElseActions);

            // Build human-readable summaries and embedded metadata JSON for full round-trip introspection & modification
            string condSummary = BuildConditionsSummary(op.RuleConditions, logicalOp);
            string thenSummary = BuildActionsSummary(op.ThenActions);
            string elseSummary = BuildActionsSummary(effectiveElseActions);

            var metaObj = new Dictionary<string, object>
            {
                { "ruleId", functionName },
                { "name", ruleDisplayName },
                { "logicalOperator", logicalOp },
                { "triggerFields", triggerFields },
                { "conditionsSummary", condSummary },
                { "thenActionsSummary", thenSummary },
                { "elseActionsSummary", elseSummary },
                { "ruleConditions", op.RuleConditions ?? new List<BusinessRuleConditionContract>() },
                { "thenActions", op.ThenActions ?? new List<BusinessRuleActionContract>() },
                { "elseActions", effectiveElseActions }
            };
            string metaJson = JsonConvert.SerializeObject(metaObj, Formatting.None);

            string xamlPayload = SynthesizeNativeBusinessRuleXaml(table, op, "9.0.0.0", true);

            rulePlan = new BusinessRulePlan
            {
                RuleId = functionName,
                Name = ruleDisplayName,
                Description = string.Format("WHEN {0} THEN [{1}]{2}",
                    condSummary,
                    thenSummary,
                    !string.IsNullOrWhiteSpace(elseSummary) ? (" ELSE [" + elseSummary + "]") : ""),
                LogicalOperator = logicalOp,
                TriggerFields = new List<string>(triggerFields),
                ConditionsSummary = condSummary,
                ThenActionsSummary = thenSummary,
                ElseActionsSummary = elseSummary,
                RawMetaJson = metaJson,
                RawXaml = xamlPayload,
                IsNativeWorkflow = true,
                Action = ComponentAction.Update
            };

            // Emit executable Dataverse Client API JavaScript function
            var sb = new StringBuilder();
            sb.AppendLine(string.Format("function {0}(executionContext) {{", functionName));
            sb.AppendLine("    // @BR_META:" + metaJson);
            sb.AppendLine("    try {");
            sb.AppendLine("        var formContext = executionContext && executionContext.getFormContext ? executionContext.getFormContext() : Xrm.Page;");
            sb.AppendLine("        if (!formContext || typeof formContext.getAttribute !== 'function') return;");
            sb.AppendLine("        var __getFieldVal = function(fld) {");
            sb.AppendLine("            var a = formContext.getAttribute(fld);");
            sb.AppendLine("            return a ? a.getValue() : null;");
            sb.AppendLine("        };");
            sb.AppendLine("        var __getFieldText = function(fld) {");
            sb.AppendLine("            var a = formContext.getAttribute(fld);");
            sb.AppendLine("            if (!a) return '';");
            sb.AppendLine("            var v = a.getValue();");
            sb.AppendLine("            if (typeof a.getText === 'function' && a.getText() !== null && a.getText() !== undefined) return String(a.getText());");
            sb.AppendLine("            if (Array.isArray(v) && v.length > 0 && v[0].name) return String(v[0].name);");
            sb.AppendLine("            return v !== null && v !== undefined ? String(v) : '';");
            sb.AppendLine("        };");
            sb.AppendLine("        var __matchSingle = function(fld, op, expectedArr) {");
            sb.AppendLine("            var rawVal = __getFieldVal(fld);");
            sb.AppendLine("            var txtVal = __getFieldText(fld).trim().toLowerCase();");
            sb.AppendLine("            var rawStr = (rawVal !== null && rawVal !== undefined) ? String(rawVal).trim().toLowerCase() : '';");
            sb.AppendLine("            if (op === 'not-null' || op === 'not_empty' || op === 'filled') {");
            sb.AppendLine("                return rawVal !== null && rawVal !== undefined && rawStr !== '';");
            sb.AppendLine("            }");
            sb.AppendLine("            if (op === 'null' || op === 'empty' || op === 'is-null') {");
            sb.AppendLine("                return rawVal === null || rawVal === undefined || rawStr === '';");
            sb.AppendLine("            }");
            sb.AppendLine("            var firstExp = expectedArr.length > 0 ? String(expectedArr[0]).trim() : '';");
            sb.AppendLine("            var numRaw = Number(rawVal);");
            sb.AppendLine("            var numExp = Number(firstExp);");
            sb.AppendLine("            if (op === 'gt' || op === '>') return rawVal !== null && !isNaN(numRaw) && !isNaN(numExp) && numRaw > numExp;");
            sb.AppendLine("            if (op === 'ge' || op === '>=') return rawVal !== null && !isNaN(numRaw) && !isNaN(numExp) && numRaw >= numExp;");
            sb.AppendLine("            if (op === 'lt' || op === '<') return rawVal !== null && !isNaN(numRaw) && !isNaN(numExp) && numRaw < numExp;");
            sb.AppendLine("            if (op === 'le' || op === '<=') return rawVal !== null && !isNaN(numRaw) && !isNaN(numExp) && numRaw <= numExp;");
            sb.AppendLine("            if (op === 'contains' || op === 'like') {");
            sb.AppendLine("                var needle = firstExp.toLowerCase();");
            sb.AppendLine("                return txtVal.indexOf(needle) >= 0 || rawStr.indexOf(needle) >= 0;");
            sb.AppendLine("            }");
            sb.AppendLine("            if (op === 'begins-with' || op === 'startswith') {");
            sb.AppendLine("                var prefix = firstExp.toLowerCase();");
            sb.AppendLine("                return txtVal.indexOf(prefix) === 0 || rawStr.indexOf(prefix) === 0;");
            sb.AppendLine("            }");
            sb.AppendLine("            var matchedAny = expectedArr.some(function(item) {");
            sb.AppendLine("                var low = String(item).trim().toLowerCase();");
            sb.AppendLine("                if ((low === 'true' || low === 'oui' || low === '1') && rawVal === true) return true;");
            sb.AppendLine("                if ((low === 'false' || low === 'non' || low === '0') && rawVal === false) return true;");
            sb.AppendLine("                return txtVal === low || rawStr === low;");
            sb.AppendLine("            });");
            sb.AppendLine("            if (op === 'ne' || op === 'not-in' || op === 'not_in' || op === 'not_equals' || op === '!=') return !matchedAny;");
            sb.AppendLine("            return matchedAny;");
            sb.AppendLine("        };");

            string jsCondExpr = BuildJsConditionExpression(op.RuleConditions, logicalOp);
            sb.AppendLine(string.Format("        var isRuleMatch = {0};", jsCondExpr));
            sb.AppendLine("        if (isRuleMatch) {");
            BuildJsActionStatements(sb, table, op.ThenActions, "            ");
            sb.AppendLine("        } else {");
            BuildJsActionStatements(sb, table, effectiveElseActions, "            ");
            sb.AppendLine("        }");
            sb.AppendLine(string.Format("    }} catch (e) {{ console.error('Business rule {0} error:', e); }}", EscapeJsString(functionName)));
            sb.AppendLine("}");

            return sb.ToString();
        }

        private static AtomicOperationContract NormalizeToBusinessRuleContract(TablePlan table, AtomicOperationContract rawOp)
        {
            if (rawOp == null) return new AtomicOperationContract();
            var op = new AtomicOperationContract
            {
                Op = rawOp.Op,
                RuleId = rawOp.RuleId,
                RuleName = rawOp.RuleName,
                FunctionName = rawOp.FunctionName,
                DisplayName = rawOp.DisplayName,
                Description = rawOp.Description,
                LogicalGroup = !string.IsNullOrWhiteSpace(rawOp.LogicalGroup) ? rawOp.LogicalGroup : "and",
                RuleConditions = rawOp.RuleConditions != null ? new List<BusinessRuleConditionContract>(rawOp.RuleConditions) : new List<BusinessRuleConditionContract>(),
                ThenActions = rawOp.ThenActions != null ? new List<BusinessRuleActionContract>(rawOp.ThenActions) : new List<BusinessRuleActionContract>(),
                ElseActions = rawOp.ElseActions != null ? new List<BusinessRuleActionContract>(rawOp.ElseActions) : new List<BusinessRuleActionContract>()
            };

            // If TriggerField was passed at top level and RuleConditions is empty, convert TriggerField/TriggerValues into a RuleCondition
            if (op.RuleConditions.Count == 0 && !string.IsNullOrWhiteSpace(rawOp.TriggerField))
            {
                var vals = new List<string>();
                if (rawOp.TriggerValues != null && rawOp.TriggerValues.Count > 0) vals.AddRange(rawOp.TriggerValues);
                else if (!string.IsNullOrWhiteSpace(rawOp.FilterValue)) vals.Add(rawOp.FilterValue);

                string condOp = !string.IsNullOrWhiteSpace(rawOp.FilterOperator)
                    ? rawOp.FilterOperator
                    : (!string.IsNullOrWhiteSpace(rawOp.OperatorType) ? rawOp.OperatorType : (vals.Count > 0 ? "in" : "not-null"));

                op.RuleConditions.Add(new BusinessRuleConditionContract
                {
                    Field = rawOp.TriggerField,
                    Operator = condOp,
                    Value = vals.Count == 1 ? vals[0] : string.Empty,
                    Values = vals
                });
            }

            // Also support ViewFilterConditionContract in rawOp.Conditions if AI populated "conditions" instead of "ruleConditions"
            if (op.RuleConditions.Count == 0 && rawOp.Conditions != null && rawOp.Conditions.Count > 0)
            {
                foreach (var vc in rawOp.Conditions)
                {
                    if (vc == null || string.IsNullOrWhiteSpace(vc.Attribute)) continue;
                    var vals = vc.Values != null ? new List<string>(vc.Values) : new List<string>();
                    if (!string.IsNullOrWhiteSpace(vc.Value) && !vals.Contains(vc.Value)) vals.Add(vc.Value);
                    op.RuleConditions.Add(new BusinessRuleConditionContract
                    {
                        Field = vc.Attribute,
                        Operator = !string.IsNullOrWhiteSpace(vc.Operator) ? vc.Operator : "eq",
                        Value = vc.Value,
                        Values = vals
                    });
                }
            }

            // If ThenActions is empty, synthesize ThenActions from specialized top-level op properties
            string actName = (rawOp.Op ?? "").Trim().ToLowerInvariant();
            if (op.ThenActions.Count == 0)
            {
                var targets = new List<string>();
                if (!string.IsNullOrWhiteSpace(rawOp.Target)) targets.Add(rawOp.Target);
                if (rawOp.Fields != null)
                {
                    foreach (var f in rawOp.Fields)
                    {
                        if (!string.IsNullOrWhiteSpace(f) && !targets.Contains(f)) targets.Add(f);
                    }
                }

                if (actName.Contains("lock") || actName.Contains("readonly") || actName.Contains("disabled"))
                {
                    bool lockIt = !rawOp.Disabled.HasValue || rawOp.Disabled.Value;
                    op.ThenActions.Add(new BusinessRuleActionContract
                    {
                        ActionType = lockIt ? "lock_field" : "unlock_field",
                        Target = rawOp.Target,
                        Targets = targets
                    });
                }
                else if (actName.Contains("require"))
                {
                    bool reqIt = !rawOp.Required.HasValue || rawOp.Required.Value;
                    op.ThenActions.Add(new BusinessRuleActionContract
                    {
                        ActionType = reqIt ? "set_required" : "set_optional",
                        Target = rawOp.Target,
                        Targets = targets
                    });
                }
                else if (actName.Contains("calc") || actName.Contains("formula") || !string.IsNullOrWhiteSpace(rawOp.Formula))
                {
                    op.ThenActions.Add(new BusinessRuleActionContract
                    {
                        ActionType = "calculate_field",
                        Target = rawOp.Target,
                        Formula = rawOp.Formula ?? rawOp.ValueToSet
                    });
                }
                else if (actName.Contains("set_field_value") || actName.Contains("set_value") || !string.IsNullOrWhiteSpace(rawOp.ValueToSet))
                {
                    op.ThenActions.Add(new BusinessRuleActionContract
                    {
                        ActionType = "set_field_value",
                        Target = rawOp.Target,
                        Targets = targets,
                        Value = rawOp.ValueToSet ?? rawOp.FilterValue
                    });
                }
                else if (actName.Contains("error") || actName.Contains("notification"))
                {
                    op.ThenActions.Add(new BusinessRuleActionContract
                    {
                        ActionType = "show_error",
                        Target = rawOp.Target,
                        Targets = targets,
                        Value = !string.IsNullOrWhiteSpace(rawOp.ErrorMessage) ? rawOp.ErrorMessage : rawOp.ValueToSet
                    });
                }
                else if (actName.Contains("section") || actName.Contains("tab"))
                {
                    bool show = rawOp.Visible.HasValue ? rawOp.Visible.Value : false;
                    if (!string.IsNullOrWhiteSpace(rawOp.Section) && !targets.Contains(rawOp.Section)) targets.Add(rawOp.Section);
                    if (!string.IsNullOrWhiteSpace(rawOp.Tab) && !targets.Contains(rawOp.Tab)) targets.Add(rawOp.Tab);
                    op.ThenActions.Add(new BusinessRuleActionContract
                    {
                        ActionType = show ? "show_section" : "hide_section",
                        Target = rawOp.Section ?? rawOp.Tab ?? rawOp.Target,
                        Targets = targets
                    });
                }
                else if (actName.Contains("option") && rawOp.Options != null && rawOp.Options.Count > 0)
                {
                    op.ThenActions.Add(new BusinessRuleActionContract
                    {
                        ActionType = string.Equals(rawOp.OperatorType, "keep_only", StringComparison.OrdinalIgnoreCase)
                            ? "keep_only_options"
                            : "remove_options",
                        Target = rawOp.Target,
                        Options = rawOp.Options
                    });
                }
                else if (rawOp.Visible.HasValue || actName.Contains("visib") || actName.Contains("show") || actName.Contains("hide"))
                {
                    bool show = rawOp.Visible.HasValue ? rawOp.Visible.Value : !actName.Contains("hide");
                    op.ThenActions.Add(new BusinessRuleActionContract
                    {
                        ActionType = show ? "show_field" : "hide_field",
                        Target = rawOp.Target,
                        Targets = targets,
                        ClearValueWhenHidden = rawOp.ClearValueWhenHidden ?? true
                    });
                }
            }

            return op;
        }

        private static string BuildJsConditionExpression(List<BusinessRuleConditionContract> conditions, string logicalOp)
        {
            if (conditions == null || conditions.Count == 0)
                return "true";

            var parts = new List<string>();
            foreach (var c in conditions)
            {
                if (c == null || string.IsNullOrWhiteSpace(c.Field)) continue;
                string op = !string.IsNullOrWhiteSpace(c.Operator) ? c.Operator.Trim().ToLowerInvariant() : "eq";
                var vals = new List<string>();
                if (c.Values != null && c.Values.Count > 0) vals.AddRange(c.Values.Where(v => v != null));
                if (!string.IsNullOrWhiteSpace(c.Value) && !vals.Contains(c.Value)) vals.Add(c.Value);

                string jsArr = "[" + string.Join(", ", vals.Select(v => "'" + EscapeJsString(v.Trim()) + "'")) + "]";
                parts.Add(string.Format("__matchSingle('{0}', '{1}', {2})",
                    EscapeJsString(c.Field),
                    EscapeJsString(op),
                    jsArr));
            }

            if (parts.Count == 0) return "true";
            string joiner = string.Equals(logicalOp, "or", StringComparison.OrdinalIgnoreCase) ? " || " : " && ";
            return "(" + string.Join(joiner, parts) + ")";
        }

        private static List<BusinessRuleActionContract> SynthesizeAutoReverseElseActions(
            List<BusinessRuleActionContract> thenActions,
            List<BusinessRuleActionContract> explicitElseActions)
        {
            var result = new List<BusinessRuleActionContract>();
            if (explicitElseActions != null && explicitElseActions.Count > 0)
            {
                result.AddRange(explicitElseActions);
            }

            if (thenActions == null || thenActions.Count == 0)
                return result;

            var coveredTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var ea in result)
            {
                if (ea == null) continue;
                if (!string.IsNullOrWhiteSpace(ea.Target)) coveredTargets.Add(ea.ActionType + ":" + ea.Target);
                if (ea.Targets != null)
                {
                    foreach (var t in ea.Targets) coveredTargets.Add(ea.ActionType + ":" + t);
                }
            }

            foreach (var ta in thenActions)
            {
                if (ta == null || string.IsNullOrWhiteSpace(ta.ActionType)) continue;
                string type = ta.ActionType.Trim().ToLowerInvariant();
                string inverseType = null;

                if (type == "show_field" || type == "show") inverseType = "hide_field";
                else if (type == "hide_field" || type == "hide") inverseType = "show_field";
                else if (type == "lock_field" || type == "lock" || type == "disable_field") inverseType = "unlock_field";
                else if (type == "unlock_field" || type == "unlock" || type == "enable_field") inverseType = "lock_field";
                else if (type == "set_required" || type == "require_field" || type == "required") inverseType = "set_optional";
                else if (type == "set_optional" || type == "optional") inverseType = "set_required";
                else if (type == "show_section") inverseType = "hide_section";
                else if (type == "hide_section") inverseType = "show_section";
                else if (type == "show_tab") inverseType = "hide_tab";
                else if (type == "hide_tab") inverseType = "show_tab";
                else if (type == "show_error" || type == "set_notification") inverseType = "clear_error";
                else if (type == "show_form_notification") inverseType = "clear_form_notification";
                else if (type == "remove_options" || type == "keep_only_options" || type == "filter_options") inverseType = "restore_options";

                if (inverseType == null) continue;

                // Only add auto-reverse if explicitElseActions didn't already define an action on the same target
                string primaryTgt = ta.Target ?? (ta.Targets != null && ta.Targets.Count > 0 ? ta.Targets[0] : "");
                bool alreadyHandled = result.Any(e =>
                    string.Equals(e.Target, primaryTgt, StringComparison.OrdinalIgnoreCase) &&
                    AreSameActionFamily(type, (e.ActionType ?? "").Trim().ToLowerInvariant()));

                if (!alreadyHandled)
                {
                    result.Add(new BusinessRuleActionContract
                    {
                        ActionType = inverseType,
                        Target = ta.Target,
                        Targets = ta.Targets != null ? new List<string>(ta.Targets) : new List<string>(),
                        ClearValueWhenHidden = ta.ClearValueWhenHidden ?? true
                    });
                }
            }

            return result;
        }

        private static bool AreSameActionFamily(string a, string b)
        {
            if (a.Contains("field") && (a.Contains("show") || a.Contains("hide")) && (b.Contains("show") || b.Contains("hide"))) return true;
            if ((a.Contains("lock") || a.Contains("disable")) && (b.Contains("lock") || b.Contains("disable"))) return true;
            if ((a.Contains("require") || a.Contains("optional")) && (b.Contains("require") || b.Contains("optional"))) return true;
            if (a.Contains("section") && b.Contains("section")) return true;
            if (a.Contains("tab") && b.Contains("tab")) return true;
            if (a.Contains("error") && b.Contains("error")) return true;
            if (a.Contains("option") && b.Contains("option")) return true;
            return false;
        }

        private static void BuildJsActionStatements(
            StringBuilder sb,
            TablePlan table,
            List<BusinessRuleActionContract> actions,
            string indent)
        {
            if (actions == null || actions.Count == 0) return;

            foreach (var act in actions)
            {
                if (act == null || string.IsNullOrWhiteSpace(act.ActionType)) continue;
                string type = act.ActionType.Trim().ToLowerInvariant();

                var targets = new List<string>();
                if (!string.IsNullOrWhiteSpace(act.Target)) targets.Add(act.Target.Trim());
                if (act.Targets != null)
                {
                    foreach (var t in act.Targets)
                    {
                        if (!string.IsNullOrWhiteSpace(t) && !targets.Contains(t.Trim(), StringComparer.OrdinalIgnoreCase))
                            targets.Add(t.Trim());
                    }
                }

                string jsTargets = "[" + string.Join(", ", targets.Select(t => "'" + EscapeJsString(t) + "'")) + "]";

                if (type == "show_field" || type == "show" || type == "hide_field" || type == "hide")
                {
                    bool vis = type.StartsWith("show");
                    bool clearOnHide = !vis && (!act.ClearValueWhenHidden.HasValue || act.ClearValueWhenHidden.Value);
                    sb.AppendLine(string.Format("{0}{1}.forEach(function(fld) {{", indent, jsTargets));
                    sb.AppendLine(string.Format("{0}    var c = formContext.getControl(fld); if (c && c.setVisible) c.setVisible({1});", indent, vis ? "true" : "false"));
                    sb.AppendLine(string.Format("{0}    var a = formContext.getAttribute(fld);", indent));
                    sb.AppendLine(string.Format("{0}    if (a && a.controls && a.controls.forEach) a.controls.forEach(function(ctrl) {{ if (ctrl && ctrl.setVisible) ctrl.setVisible({1}); }});", indent, vis ? "true" : "false"));
                    if (clearOnHide)
                    {
                        sb.AppendLine(string.Format("{0}    if (a && a.getValue() !== null) a.setValue(null);", indent));
                    }
                    sb.AppendLine(string.Format("{0}}});", indent));
                }
                else if (type == "lock_field" || type == "lock" || type == "disable_field" ||
                         type == "unlock_field" || type == "unlock" || type == "enable_field")
                {
                    bool disabled = type == "lock_field" || type == "lock" || type == "disable_field";
                    sb.AppendLine(string.Format("{0}{1}.forEach(function(fld) {{", indent, jsTargets));
                    sb.AppendLine(string.Format("{0}    var c = formContext.getControl(fld); if (c && c.setDisabled) c.setDisabled({1});", indent, disabled ? "true" : "false"));
                    sb.AppendLine(string.Format("{0}    var a = formContext.getAttribute(fld);", indent));
                    sb.AppendLine(string.Format("{0}    if (a && a.controls && a.controls.forEach) a.controls.forEach(function(ctrl) {{ if (ctrl && ctrl.setDisabled) ctrl.setDisabled({1}); }});", indent, disabled ? "true" : "false"));
                    sb.AppendLine(string.Format("{0}}});", indent));
                }
                else if (type == "set_required" || type == "require_field" || type == "required" ||
                         type == "set_optional" || type == "optional" || type == "set_recommended")
                {
                    string reqLevel = (type == "set_optional" || type == "optional")
                        ? "none"
                        : (type == "set_recommended" ? "recommended" : "required");
                    sb.AppendLine(string.Format("{0}{1}.forEach(function(fld) {{", indent, jsTargets));
                    sb.AppendLine(string.Format("{0}    var a = formContext.getAttribute(fld); if (a && a.setRequiredLevel) a.setRequiredLevel('{1}');", indent, reqLevel));
                    sb.AppendLine(string.Format("{0}}});", indent));
                }
                else if (type == "clear_field_value" || type == "clear_value")
                {
                    sb.AppendLine(string.Format("{0}{1}.forEach(function(fld) {{", indent, jsTargets));
                    sb.AppendLine(string.Format("{0}    var a = formContext.getAttribute(fld); if (a && a.getValue() !== null) a.setValue(null);", indent));
                    sb.AppendLine(string.Format("{0}}});", indent));
                }
                else if (type == "set_field_value" || type == "set_value")
                {
                    string rawVal = act.Value ?? "";
                    sb.AppendLine(string.Format("{0}{1}.forEach(function(fld) {{", indent, jsTargets));
                    sb.AppendLine(string.Format("{0}    var a = formContext.getAttribute(fld); if (!a) return;", indent));
                    sb.AppendLine(string.Format("{0}    var rawTargetVal = '{1}';", indent, EscapeJsString(rawVal)));
                    sb.AppendLine(string.Format("{0}    if (rawTargetVal.toLowerCase() === 'today' || rawTargetVal.toLowerCase() === 'now') {{ a.setValue(new Date()); return; }}", indent));
                    sb.AppendLine(string.Format("{0}    if (typeof a.getOptions === 'function') {{", indent));
                    sb.AppendLine(string.Format("{0}        var opts = a.getOptions() || [];", indent));
                    sb.AppendLine(string.Format("{0}        for (var i = 0; i < opts.length; i++) {{", indent));
                    sb.AppendLine(string.Format("{0}            if (opts[i] && (String(opts[i].text).trim().toLowerCase() === rawTargetVal.trim().toLowerCase() || String(opts[i].value) === rawTargetVal.trim())) {{", indent));
                    sb.AppendLine(string.Format("{0}                a.setValue(opts[i].value); return;", indent));
                    sb.AppendLine(string.Format("{0}            }}", indent));
                    sb.AppendLine(string.Format("{0}        }}", indent));
                    sb.AppendLine(string.Format("{0}    }}", indent));
                    sb.AppendLine(string.Format("{0}    var aType = typeof a.getAttributeType === 'function' ? a.getAttributeType() : '';", indent));
                    sb.AppendLine(string.Format("{0}    if (aType === 'boolean') {{ a.setValue(rawTargetVal.toLowerCase() === 'true' || rawTargetVal.toLowerCase() === 'oui' || rawTargetVal === '1'); }}", indent));
                    sb.AppendLine(string.Format("{0}    else if (aType === 'integer' || aType === 'decimal' || aType === 'double' || aType === 'money' || (!isNaN(Number(rawTargetVal)) && rawTargetVal.trim() !== '' && aType !== 'string' && aType !== 'memo')) {{ a.setValue(Number(rawTargetVal)); }}", indent));
                    sb.AppendLine(string.Format("{0}    else {{ a.setValue(rawTargetVal); }}", indent));
                    sb.AppendLine(string.Format("{0}}});", indent));
                }
                else if (type == "calculate_field" || type == "set_formula" || type == "calculate")
                {
                    string tgt = targets.Count > 0 ? targets[0] : act.Target;
                    string expr = !string.IsNullOrWhiteSpace(act.Formula) ? act.Formula : (act.Value ?? "0");
                    string jsExpr = Regex.Replace(expr, @"\{([a-zA-Z0-9_]+)\}", match =>
                    {
                        string fLogical = ResolveFieldLogicalName(table, match.Groups[1].Value);
                        return string.Format("(Number(__getFieldVal('{0}')) || 0)", EscapeJsString(fLogical));
                    });
                    sb.AppendLine(string.Format("{0}var calcAttr = formContext.getAttribute('{1}');", indent, EscapeJsString(tgt)));
                    sb.AppendLine(string.Format("{0}if (calcAttr) {{ var calcRes = ({1}); if (!isNaN(calcRes)) calcAttr.setValue(calcRes); }}", indent, jsExpr));
                }
                else if (type == "show_section" || type == "hide_section" || type == "show_tab" || type == "hide_tab")
                {
                    bool vis = type.StartsWith("show");
                    sb.AppendLine(string.Format("{0}if (formContext.ui && formContext.ui.tabs) {{", indent));
                    sb.AppendLine(string.Format("{0}    var allTabs = formContext.ui.tabs.get();", indent));
                    sb.AppendLine(string.Format("{0}    {1}.forEach(function(tgt) {{", indent, jsTargets));
                    sb.AppendLine(string.Format("{0}        var low = String(tgt).trim().toLowerCase();", indent));
                    sb.AppendLine(string.Format("{0}        allTabs.forEach(function(tab) {{", indent));
                    sb.AppendLine(string.Format("{0}            var tName = (tab.getName ? tab.getName() : '') || '';", indent));
                    sb.AppendLine(string.Format("{0}            var tLabel = (tab.getLabel ? tab.getLabel() : '') || '';", indent));
                    sb.AppendLine(string.Format("{0}            if (tName.toLowerCase() === low || tLabel.toLowerCase() === low) tab.setVisible({1});", indent, vis ? "true" : "false"));
                    sb.AppendLine(string.Format("{0}            if (tab.sections && tab.sections.get) {{", indent));
                    sb.AppendLine(string.Format("{0}                tab.sections.get().forEach(function(sec) {{", indent));
                    sb.AppendLine(string.Format("{0}                    var sName = (sec.getName ? sec.getName() : '') || '';", indent));
                    sb.AppendLine(string.Format("{0}                    var sLabel = (sec.getLabel ? sec.getLabel() : '') || '';", indent));
                    sb.AppendLine(string.Format("{0}                    if (sName.toLowerCase() === low || sLabel.toLowerCase() === low) sec.setVisible({1});", indent, vis ? "true" : "false"));
                    sb.AppendLine(string.Format("{0}                }});", indent));
                    sb.AppendLine(string.Format("{0}            }}", indent));
                    sb.AppendLine(string.Format("{0}        }});", indent));
                    sb.AppendLine(string.Format("{0}    }});", indent));
                    sb.AppendLine(string.Format("{0}}}", indent));
                }
                else if (type == "show_error" || type == "set_notification" || type == "clear_error" || type == "clear_notification")
                {
                    bool setErr = type == "show_error" || type == "set_notification";
                    string msg = !string.IsNullOrWhiteSpace(act.Value) ? act.Value : "Business rule validation error.";
                    sb.AppendLine(string.Format("{0}{1}.forEach(function(fld) {{", indent, jsTargets));
                    sb.AppendLine(string.Format("{0}    var c = formContext.getControl(fld); if (!c) return;", indent));
                    sb.AppendLine(string.Format("{0}    var nId = 'br_notif_' + fld;", indent));
                    if (setErr)
                        sb.AppendLine(string.Format("{0}    if (c.setNotification) c.setNotification('{1}', nId);", indent, EscapeJsString(msg)));
                    else
                        sb.AppendLine(string.Format("{0}    if (c.clearNotification) c.clearNotification(nId);", indent));
                    sb.AppendLine(string.Format("{0}}});", indent));
                }
                else if (type == "show_form_notification" || type == "clear_form_notification")
                {
                    string nId = "br_form_banner_" + SanitizeIdentifier(act.Target ?? "global");
                    if (type == "show_form_notification")
                    {
                        string msg = !string.IsNullOrWhiteSpace(act.Value) ? act.Value : "Important notice";
                        string lvl = !string.IsNullOrWhiteSpace(act.NotificationLevel) ? act.NotificationLevel.ToUpperInvariant() : "WARNING";
                        sb.AppendLine(string.Format("{0}if (formContext.ui && formContext.ui.setFormNotification) formContext.ui.setFormNotification('{1}', '{2}', '{3}');",
                            indent, EscapeJsString(msg), EscapeJsString(lvl), EscapeJsString(nId)));
                    }
                    else
                    {
                        sb.AppendLine(string.Format("{0}if (formContext.ui && formContext.ui.clearFormNotification) formContext.ui.clearFormNotification('{1}');",
                            indent, EscapeJsString(nId)));
                    }
                }
                else if (type == "remove_options" || type == "keep_only_options" || type == "filter_options" || type == "restore_options")
                {
                    string tgt = targets.Count > 0 ? targets[0] : act.Target;
                    string cacheKey = "__origOpts_" + SanitizeIdentifier(tgt);
                    var opts = act.Options ?? new List<string>();
                    string jsOpts = "[" + string.Join(", ", opts.Select(o => "'" + EscapeJsString(o.Trim()) + "'")) + "]";
                    sb.AppendLine(string.Format("{0}var optAttr = formContext.getAttribute('{1}'); var optCtrl = formContext.getControl('{1}');", indent, EscapeJsString(tgt)));
                    sb.AppendLine(string.Format("{0}if (optAttr && optCtrl && typeof optAttr.getOptions === 'function') {{", indent));
                    sb.AppendLine(string.Format("{0}    if (!window.{1}) window.{1} = optAttr.getOptions();", indent, cacheKey));
                    sb.AppendLine(string.Format("{0}    var curV = optAttr.getValue();", indent));
                    sb.AppendLine(string.Format("{0}    if (optCtrl.clearOptions) {{ optCtrl.clearOptions(); (window.{1} || []).forEach(function(o) {{ if (o && o.text) optCtrl.addOption(o); }}); }}", indent, cacheKey));
                    if (type != "restore_options")
                    {
                        bool keepOnly = type == "keep_only_options";
                        sb.AppendLine(string.Format("{0}    var filterList = {1};", indent, jsOpts));
                        sb.AppendLine(string.Format("{0}    (window.{1} || []).forEach(function(o) {{", indent, cacheKey));
                        sb.AppendLine(string.Format("{0}        if (!o) return;", indent));
                        sb.AppendLine(string.Format("{0}        var t = String(o.text || '').trim().toLowerCase(); var v = String(o.value || '').trim().toLowerCase();", indent));
                        sb.AppendLine(string.Format("{0}        var inList = filterList.some(function(x) {{ var lx = String(x).trim().toLowerCase(); return lx === t || lx === v; }});", indent));
                        sb.AppendLine(string.Format("{0}        if ({1}inList && optCtrl.removeOption) optCtrl.removeOption(o.value);", indent, keepOnly ? "!" : ""));
                        sb.AppendLine(string.Format("{0}    }});", indent));
                    }
                    sb.AppendLine(string.Format("{0}    if (curV !== null && curV !== undefined) optAttr.setValue(curV);", indent));
                    sb.AppendLine(string.Format("{0}}}", indent));
                }
            }
        }

        private static string BuildConditionsSummary(List<BusinessRuleConditionContract> conditions, string logicalOp)
        {
            if (conditions == null || conditions.Count == 0) return "Always (OnLoad)";
            var items = new List<string>();
            foreach (var c in conditions)
            {
                if (c == null || string.IsNullOrWhiteSpace(c.Field)) continue;
                var vals = new List<string>();
                if (c.Values != null && c.Values.Count > 0) vals.AddRange(c.Values);
                else if (!string.IsNullOrWhiteSpace(c.Value)) vals.Add(c.Value);
                string valText = vals.Count > 0 ? (" [" + string.Join(", ", vals) + "]") : "";
                items.Add(string.Format("{0} {1}{2}", c.Field, c.Operator ?? "eq", valText));
            }
            return items.Count > 0 ? string.Join(" " + (logicalOp ?? "AND").ToUpperInvariant() + " ", items) : "Always";
        }

        private static string BuildActionsSummary(List<BusinessRuleActionContract> actions)
        {
            if (actions == null || actions.Count == 0) return string.Empty;
            var items = new List<string>();
            foreach (var a in actions)
            {
                if (a == null || string.IsNullOrWhiteSpace(a.ActionType)) continue;
                var tgts = new List<string>();
                if (!string.IsNullOrWhiteSpace(a.Target)) tgts.Add(a.Target);
                if (a.Targets != null)
                {
                    foreach (var t in a.Targets)
                    {
                        if (!string.IsNullOrWhiteSpace(t) && !tgts.Contains(t)) tgts.Add(t);
                    }
                }
                string tgtText = tgts.Count > 0 ? string.Join(", ", tgts) : "-";
                string extra = !string.IsNullOrWhiteSpace(a.Formula)
                    ? (" = " + a.Formula)
                    : (!string.IsNullOrWhiteSpace(a.Value) ? (" -> '" + a.Value + "'") : "");
                items.Add(string.Format("{0}({1}{2})", a.ActionType, tgtText, extra));
            }
            return string.Join("; ", items);
        }

        /// <summary>
        /// Reverse-engineers active Business Rules from a table's JavaScript WebResources (both @BR_META-tagged
        /// composite rules and legacy rule_* functions) so the AI Copilot and UI can inspect, modify, or delete them.
        /// </summary>
        public static List<BusinessRulePlan> ExtractBusinessRulesFromScripts(TablePlan table)
        {
            var results = new List<BusinessRulePlan>();
            if (table == null || table.ClientScripts == null) return results;

            var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var script in table.ClientScripts)
            {
                if (script == null || string.IsNullOrWhiteSpace(script.JavaScriptCode)) continue;
                string code = script.JavaScriptCode;

                // 1. Parse structured // @BR_META:{...} headers
                foreach (Match m in Regex.Matches(code, @"//\s*@BR_META:(\{[^\r\n]+\})"))
                {
                    string json = m.Groups[1].Value;
                    try
                    {
                        var dict = JsonConvert.DeserializeObject<Dictionary<string, object>>(json);
                        if (dict != null && dict.ContainsKey("ruleId"))
                        {
                            string rId = Convert.ToString(dict["ruleId"]);
                            if (!string.IsNullOrWhiteSpace(rId) && !seenIds.Contains(rId))
                            {
                                seenIds.Add(rId);
                                string rName = dict.ContainsKey("name") ? Convert.ToString(dict["name"]) : rId;
                                string lOp = dict.ContainsKey("logicalOperator") ? Convert.ToString(dict["logicalOperator"]) : "and";
                                string cSum = dict.ContainsKey("conditionsSummary") ? Convert.ToString(dict["conditionsSummary"]) : "";
                                string tSum = dict.ContainsKey("thenActionsSummary") ? Convert.ToString(dict["thenActionsSummary"]) : "";
                                string eSum = dict.ContainsKey("elseActionsSummary") ? Convert.ToString(dict["elseActionsSummary"]) : "";

                                var trigList = new List<string>();
                                if (dict.ContainsKey("triggerFields") && dict["triggerFields"] is Newtonsoft.Json.Linq.JArray)
                                {
                                    foreach (var tok in (Newtonsoft.Json.Linq.JArray)dict["triggerFields"])
                                    {
                                        string tf = tok.ToString();
                                        if (!string.IsNullOrWhiteSpace(tf)) trigList.Add(tf);
                                    }
                                }

                                results.Add(new BusinessRulePlan
                                {
                                    RuleId = rId,
                                    Name = rName,
                                    LogicalOperator = lOp,
                                    TriggerFields = trigList,
                                    ConditionsSummary = cSum,
                                    ThenActionsSummary = tSum,
                                    ElseActionsSummary = eSum,
                                    Description = string.Format("WHEN {0} THEN [{1}]{2}",
                                        cSum, tSum, !string.IsNullOrWhiteSpace(eSum) ? (" ELSE [" + eSum + "]") : ""),
                                    RawMetaJson = json,
                                    IsNativeWorkflow = false,
                                    Action = ComponentAction.Unchanged
                                });
                            }
                        }
                    }
                    catch { }
                }

                // 2. Also detect any legacy rule_* or br_* functions without @BR_META
                foreach (Match fm in Regex.Matches(code, @"\bfunction\s+((?:br|rule)_[a-zA-Z0-9_]+)\s*\("))
                {
                    string fnName = fm.Groups[1].Value;
                    if (!seenIds.Contains(fnName))
                    {
                        seenIds.Add(fnName);
                        results.Add(new BusinessRulePlan
                        {
                            RuleId = fnName,
                            Name = fnName,
                            Description = string.Format("Active form rule function '{0}' in {1}", fnName, script.ScriptName),
                            IsNativeWorkflow = false,
                            Action = ComponentAction.Unchanged
                        });
                    }
                }
            }

            return results;
        }

        // =========================================================================================
        // NATIVE DATAVERSE / DYNAMICS 365 BUSINESS RULE WF4 XAML SYNTHESIZER & PARSER (category = 2)
        // Generates genuine Microsoft.Crm.Workflow.Activities.ConditionSequence + mcwc:* XAML
        // so Business Rules appear and execute natively inside Dynamics 365 / Power Apps!
        // =========================================================================================

        /// <summary>
        /// Returns true ONLY when a rule contains actions that native Dynamics 365 Business Rules (category = 2)
        /// cannot execute natively (e.g. hiding/showing tabs or sections, dynamically removing Choice options,
        /// or form-wide banner notifications). Standard field visibility, lock/unlock, required/optional,
        /// set field value, clear value, and field error notifications are 100% native Business Rules!
        /// </summary>
        public static bool RequiresClientJavaScriptFallback(TablePlan table, AtomicOperationContract rawOp)
        {
            var op = NormalizeToBusinessRuleContract(table, rawOp);
            var allActions = new List<BusinessRuleActionContract>();
            if (op.ThenActions != null) allActions.AddRange(op.ThenActions);
            if (op.ElseActions != null) allActions.AddRange(op.ElseActions);

            foreach (var a in allActions)
            {
                if (a == null || string.IsNullOrWhiteSpace(a.ActionType)) continue;
                string t = a.ActionType.Trim().ToLowerInvariant();
                if (t.Contains("section") || t.Contains("tab") || t.Contains("option") ||
                    t == "show_form_notification" || t == "clear_form_notification" ||
                    t == "calculate_field" || t == "set_formula" || t == "calculate")
                {
                    return true;
                }
            }
            return false;
        }

        public static string SynthesizeNativeBusinessRuleXaml(
            TablePlan table,
            AtomicOperationContract rawOp,
            string sdkVersion = "9.0.0.0",
            bool includeMcwcClientActivities = true,
            Func<string, string, string> optionValueResolver = null,
            bool includeStepLabels = false,
            int languageCode = 1033,
            Guid? workflowId = null)
        {
            var op = NormalizeToBusinessRuleContract(table, rawOp);
            string ver = !string.IsNullOrWhiteSpace(sdkVersion) ? sdkVersion.Trim() : "9.0.0.0";
            int langLcid = languageCode > 0 ? languageCode : 1033;
            string wfClassName = "XrmWorkflow" + (workflowId.HasValue && workflowId.Value != Guid.Empty
                ? workflowId.Value.ToString("N")
                : "00000000000000000000000000000000");
            string entityLogical = (table != null && !string.IsNullOrWhiteSpace(table.SchemaName))
                ? table.SchemaName.ToLowerInvariant().Trim()
                : "account";
            string primaryAttr = (table != null && !string.IsNullOrWhiteSpace(table.PrimaryAttributeName))
                ? table.PrimaryAttributeName.ToLowerInvariant().Trim()
                : (entityLogical.Contains("_") ? entityLogical.Split('_')[0] + "_name" : "name");

            var conditions = new List<BusinessRuleConditionContract>();
            if (op.RuleConditions != null)
            {
                foreach (var c in op.RuleConditions)
                {
                    if (c == null || string.IsNullOrWhiteSpace(c.Field)) continue;
                    string resolvedField = ResolveFieldLogicalName(table, c.Field);
                    if (string.IsNullOrWhiteSpace(resolvedField)) continue;
                    var vals = new List<string>();
                    if (c.Values != null && c.Values.Count > 0) vals.AddRange(c.Values.Where(v => v != null));
                    if (!string.IsNullOrWhiteSpace(c.Value) && !vals.Contains(c.Value)) vals.Add(c.Value);
                    conditions.Add(new BusinessRuleConditionContract
                    {
                        Field = resolvedField,
                        Operator = !string.IsNullOrWhiteSpace(c.Operator) ? c.Operator : "eq",
                        Value = vals.Count > 0 ? vals[0] : (c.Value ?? ""),
                        Values = vals
                    });
                }
            }

            if (conditions.Count == 0)
            {
                conditions.Add(new BusinessRuleConditionContract
                {
                    Field = primaryAttr,
                    Operator = "not-null",
                    Value = "",
                    Values = new List<string>()
                });
            }

            var thenActions = new List<BusinessRuleActionContract>();
            if (op.ThenActions != null)
            {
                foreach (var ta in op.ThenActions)
                {
                    if (ta == null || string.IsNullOrWhiteSpace(ta.ActionType)) continue;
                    thenActions.Add(CloneAndResolveActionTargets(table, ta));
                }
            }

            var rawElseActions = new List<BusinessRuleActionContract>();
            if (op.ElseActions != null)
            {
                foreach (var ea in op.ElseActions)
                {
                    if (ea == null || string.IsNullOrWhiteSpace(ea.ActionType)) continue;
                    rawElseActions.Add(CloneAndResolveActionTargets(table, ea));
                }
            }

            var effectiveElseActions = SynthesizeAutoReverseElseActions(thenActions, rawElseActions);
            bool hasElseBranch = effectiveElseActions != null && effectiveElseActions.Count > 0;
            bool isOrLogical = !string.IsNullOrWhiteSpace(op.LogicalGroup) &&
                               op.LogicalGroup.Trim().Equals("or", StringComparison.OrdinalIgnoreCase);

            bool usesSetMessage =
                thenActions.Any(a => a != null && (string.Equals(a.ActionType, "show_error", StringComparison.OrdinalIgnoreCase) || string.Equals(a.ActionType, "set_notification", StringComparison.OrdinalIgnoreCase))) ||
                (effectiveElseActions != null && effectiveElseActions.Any(a => a != null && (string.Equals(a.ActionType, "show_error", StringComparison.OrdinalIgnoreCase) || string.Equals(a.ActionType, "set_notification", StringComparison.OrdinalIgnoreCase))));

            var sb = new StringBuilder();
            string mcwoNs = (usesSetMessage || includeStepLabels)
                ? string.Format(" xmlns:mcwo=\"clr-namespace:Microsoft.Crm.Workflow.ObjectModel;assembly=Microsoft.Crm, Version={0}, Culture=neutral, PublicKeyToken=31bf3856ad364e35\"", ver)
                : "";
            sb.AppendLine("<?xml version=\"1.0\" encoding=\"utf-16\"?>");
            sb.AppendLine(string.Format(
                "<Activity x:Class=\"{2}\" xmlns=\"http://schemas.microsoft.com/netfx/2009/xaml/activities\" xmlns:mcwc=\"clr-namespace:Microsoft.Crm.Workflow.ClientActivities;assembly=Microsoft.Crm.Workflow, Version={0}, Culture=neutral, PublicKeyToken=31bf3856ad364e35\"{1} xmlns:mva=\"clr-namespace:Microsoft.VisualBasic.Activities;assembly=System.Activities, Version=4.0.0.0, Culture=neutral, PublicKeyToken=31bf3856ad364e35\" xmlns:mxs=\"clr-namespace:Microsoft.Xrm.Sdk;assembly=Microsoft.Xrm.Sdk, Version={0}, Culture=neutral, PublicKeyToken=31bf3856ad364e35\" xmlns:mxsq=\"clr-namespace:Microsoft.Xrm.Sdk.Query;assembly=Microsoft.Xrm.Sdk, Version={0}, Culture=neutral, PublicKeyToken=31bf3856ad364e35\" xmlns:mxswa=\"clr-namespace:Microsoft.Xrm.Sdk.Workflow.Activities;assembly=Microsoft.Xrm.Sdk.Workflow, Version={0}, Culture=neutral, PublicKeyToken=31bf3856ad364e35\" xmlns:s=\"clr-namespace:System;assembly=mscorlib, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089\" xmlns:scg=\"clr-namespace:System.Collections.Generic;assembly=mscorlib, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089\" xmlns:sco=\"clr-namespace:System.Collections.ObjectModel;assembly=mscorlib, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089\" xmlns:srs=\"clr-namespace:System.Runtime.Serialization;assembly=System.Runtime.Serialization, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089\" xmlns:this=\"clr-namespace:\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\">",
                ver, mcwoNs, wfClassName));
            sb.AppendLine("  <x:Members>");
            sb.AppendLine("    <x:Property Name=\"InputEntities\" Type=\"InArgument(scg:IDictionary(x:String, mxs:Entity))\" />");
            sb.AppendLine("    <x:Property Name=\"CreatedEntities\" Type=\"InArgument(scg:IDictionary(x:String, mxs:Entity))\" />");
            sb.AppendLine("  </x:Members>");
            sb.AppendLine(string.Format("  <this:{0}.InputEntities>", wfClassName));
            sb.AppendLine("    <InArgument x:TypeArguments=\"scg:IDictionary(x:String, mxs:Entity)\" />");
            sb.AppendLine(string.Format("  </this:{0}.InputEntities>", wfClassName));
            sb.AppendLine(string.Format("  <this:{0}.CreatedEntities>", wfClassName));
            sb.AppendLine("    <InArgument x:TypeArguments=\"scg:IDictionary(x:String, mxs:Entity)\" />");
            sb.AppendLine(string.Format("  </this:{0}.CreatedEntities>", wfClassName));
            sb.AppendLine("  <mva:VisualBasic.Settings>Assembly references and imported namespaces for internal implementation</mva:VisualBasic.Settings>");
            sb.AppendLine("  <mxswa:Workflow>");
            sb.AppendLine(string.Format("    <mxswa:ActivityReference AssemblyQualifiedName=\"Microsoft.Crm.Workflow.Activities.ConditionSequence, Microsoft.Crm.Workflow, Version={0}, Culture=neutral, PublicKeyToken=31bf3856ad364e35\" DisplayName=\"ConditionStep1\">", ver));
            sb.AppendLine("      <mxswa:ActivityReference.Arguments>");
            sb.AppendLine("        <InArgument x:TypeArguments=\"x:Boolean\" x:Key=\"Wait\">False</InArgument>");
            sb.AppendLine("      </mxswa:ActivityReference.Arguments>");
            sb.AppendLine("      <mxswa:ActivityReference.Properties>");
            sb.AppendLine("        <sco:Collection x:TypeArguments=\"Variable\" x:Key=\"Variables\">");
            sb.AppendLine("          <Variable x:TypeArguments=\"x:Boolean\" Default=\"False\" Name=\"ConditionBranchStep2_condition\" />");

            int varCounter = 1;
            var condVarMap = new List<Tuple<BusinessRuleConditionContract, string, string, string>>(); // cond, propVar, valVar, boolResultVar
            for (int i = 0; i < conditions.Count; i++)
            {
                var c = conditions[i];
                string xamlOp = MapOperatorToXamlConditionOperator(c.Operator);
                bool isUnary = (xamlOp == "Null" || xamlOp == "NotNull");
                string boolVar = conditions.Count == 1
                    ? "ConditionBranchStep2_condition"
                    : string.Format("ConditionBranchStep2_{0}", varCounter++);
                string propVar = string.Format("ConditionBranchStep2_{0}", varCounter++);
                string valVar = isUnary ? null : string.Format("ConditionBranchStep2_{0}", varCounter++);

                if (conditions.Count > 1)
                {
                    sb.AppendLine(string.Format("          <Variable x:TypeArguments=\"x:Boolean\" Default=\"False\" Name=\"{0}\" />", boolVar));
                }
                sb.AppendLine(string.Format("          <Variable x:TypeArguments=\"x:Object\" Name=\"{0}\" />", propVar));
                if (valVar != null)
                {
                    sb.AppendLine(string.Format("          <Variable x:TypeArguments=\"x:Object\" Name=\"{0}\" />", valVar));
                }
                condVarMap.Add(Tuple.Create(c, propVar, valVar, boolVar));
            }

            if (hasElseBranch)
            {
                sb.AppendLine("          <Variable x:TypeArguments=\"x:Boolean\" Default=\"False\" Name=\"True\" />");
                sb.AppendLine("          <Variable x:TypeArguments=\"x:Object\" Name=\"ConditionBranchStep3_1\" />");
            }

            sb.AppendLine("        </sco:Collection>");
            sb.AppendLine("        <sco:Collection x:TypeArguments=\"Activity\" x:Key=\"Activities\">");

            // Emit GetEntityProperty + EvaluateExpression + EvaluateCondition for each condition
            foreach (var item in condVarMap)
            {
                var c = item.Item1;
                string propVar = item.Item2;
                string valVar = item.Item3;
                string boolVar = item.Item4;
                string xamlOp = MapOperatorToXamlConditionOperator(c.Operator);
                bool isUnary = (xamlOp == "Null" || xamlOp == "NotNull");

                sb.AppendLine(string.Format("          <mxswa:GetEntityProperty Attribute=\"{0}\" Entity=\"[InputEntities(&quot;primaryEntity&quot;)]\" EntityName=\"{1}\" Value=\"[{2}]\">",
                    EscapeXmlAttr(c.Field), EscapeXmlAttr(entityLogical), propVar));
                sb.AppendLine("            <mxswa:GetEntityProperty.TargetType>");
                sb.AppendLine("              <InArgument x:TypeArguments=\"s:Type\">");
                sb.AppendLine("                <mxswa:ReferenceLiteral x:TypeArguments=\"s:Type\">");
                sb.AppendLine("                  <x:Null />");
                sb.AppendLine("                </mxswa:ReferenceLiteral>");
                sb.AppendLine("              </InArgument>");
                sb.AppendLine("            </mxswa:GetEntityProperty.TargetType>");
                sb.AppendLine("          </mxswa:GetEntityProperty>");

                if (!isUnary && valVar != null)
                {
                    string crmPropType, resolvedLiteral, crmTypeTag, dotNetType;
                    ResolveCrmWorkflowPropertyType(table, c.Field, c.Value, xamlOp, optionValueResolver, out crmPropType, out resolvedLiteral, out crmTypeTag, out dotNetType);

                    bool isOptionSet = crmPropType.EndsWith("OptionSetValue", StringComparison.Ordinal);
                    string paramsExpr = isOptionSet
                        ? string.Format("[New Object() {{ {0}, \"{1}\", \"{2}\" }}]", crmPropType, EscapeXmlAttr(resolvedLiteral), crmTypeTag)
                        : string.Format("[New Object() {{ {0}, \"{1}\" }}]", crmPropType, EscapeXmlAttr(resolvedLiteral));

                    sb.AppendLine(string.Format("          <mxswa:ActivityReference AssemblyQualifiedName=\"Microsoft.Crm.Workflow.Activities.EvaluateExpression, Microsoft.Crm.Workflow, Version={0}, Culture=neutral, PublicKeyToken=31bf3856ad364e35\" DisplayName=\"EvaluateExpression\">", ver));
                    sb.AppendLine("            <mxswa:ActivityReference.Arguments>");
                    sb.AppendLine("              <InArgument x:TypeArguments=\"x:String\" x:Key=\"ExpressionOperator\">CreateCrmType</InArgument>");
                    sb.AppendLine(string.Format("              <InArgument x:TypeArguments=\"s:Object[]\" x:Key=\"Parameters\">{0}</InArgument>", paramsExpr));
                    sb.AppendLine("              <InArgument x:TypeArguments=\"s:Type\" x:Key=\"TargetType\">");
                    sb.AppendLine(string.Format("                <mxswa:ReferenceLiteral x:TypeArguments=\"s:Type\" Value=\"{0}\" />", dotNetType));
                    sb.AppendLine("              </InArgument>");
                    sb.AppendLine(string.Format("              <OutArgument x:TypeArguments=\"x:Object\" x:Key=\"Result\">[{0}]</OutArgument>", valVar));
                    sb.AppendLine("            </mxswa:ActivityReference.Arguments>");
                    sb.AppendLine("          </mxswa:ActivityReference>");

                    sb.AppendLine(string.Format("          <mxswa:ActivityReference AssemblyQualifiedName=\"Microsoft.Crm.Workflow.Activities.EvaluateCondition, Microsoft.Crm.Workflow, Version={0}, Culture=neutral, PublicKeyToken=31bf3856ad364e35\" DisplayName=\"EvaluateCondition\">", ver));
                    sb.AppendLine("            <mxswa:ActivityReference.Arguments>");
                    sb.AppendLine(string.Format("              <InArgument x:TypeArguments=\"mxsq:ConditionOperator\" x:Key=\"ConditionOperator\">{0}</InArgument>", xamlOp));
                    sb.AppendLine(string.Format("              <InArgument x:TypeArguments=\"s:Object[]\" x:Key=\"Parameters\">[New Object() {{ {0} }}]</InArgument>", valVar));
                    sb.AppendLine(string.Format("              <InArgument x:TypeArguments=\"x:Object\" x:Key=\"Operand\">[{0}]</InArgument>", propVar));
                    sb.AppendLine(string.Format("              <OutArgument x:TypeArguments=\"x:Boolean\" x:Key=\"Result\">[{0}]</OutArgument>", boolVar));
                    sb.AppendLine("            </mxswa:ActivityReference.Arguments>");
                    sb.AppendLine("          </mxswa:ActivityReference>");
                }
                else
                {
                    sb.AppendLine(string.Format("          <mxswa:ActivityReference AssemblyQualifiedName=\"Microsoft.Crm.Workflow.Activities.EvaluateCondition, Microsoft.Crm.Workflow, Version={0}, Culture=neutral, PublicKeyToken=31bf3856ad364e35\" DisplayName=\"EvaluateCondition\">", ver));
                    sb.AppendLine("            <mxswa:ActivityReference.Arguments>");
                    sb.AppendLine(string.Format("              <InArgument x:TypeArguments=\"mxsq:ConditionOperator\" x:Key=\"ConditionOperator\">{0}</InArgument>", xamlOp));
                    sb.AppendLine("              <x:Null x:Key=\"Parameters\" />");
                    sb.AppendLine(string.Format("              <InArgument x:TypeArguments=\"x:Object\" x:Key=\"Operand\">[{0}]</InArgument>", propVar));
                    sb.AppendLine(string.Format("              <OutArgument x:TypeArguments=\"x:Boolean\" x:Key=\"Result\">[{0}]</OutArgument>", boolVar));
                    sb.AppendLine("            </mxswa:ActivityReference.Arguments>");
                    sb.AppendLine("          </mxswa:ActivityReference>");
                }
            }

            // Combine multiple conditions via EvaluateLogicalCondition if needed
            if (condVarMap.Count > 1)
            {
                string currentLeft = condVarMap[0].Item4;
                string logOpName = isOrLogical ? "Or" : "And";
                for (int i = 1; i < condVarMap.Count; i++)
                {
                    string rightVar = condVarMap[i].Item4;
                    string outVar = "ConditionBranchStep2_condition";
                    sb.AppendLine(string.Format("          <mxswa:ActivityReference AssemblyQualifiedName=\"Microsoft.Crm.Workflow.Activities.EvaluateLogicalCondition, Microsoft.Crm.Workflow, Version={0}, Culture=neutral, PublicKeyToken=31bf3856ad364e35\" DisplayName=\"EvaluateLogicalCondition\">", ver));
                    sb.AppendLine("            <mxswa:ActivityReference.Arguments>");
                    sb.AppendLine(string.Format("              <InArgument x:TypeArguments=\"mxsq:LogicalOperator\" x:Key=\"LogicalOperator\">{0}</InArgument>", logOpName));
                    sb.AppendLine(string.Format("              <InArgument x:TypeArguments=\"x:Boolean\" x:Key=\"LeftOperand\">[{0}]</InArgument>", currentLeft));
                    sb.AppendLine(string.Format("              <InArgument x:TypeArguments=\"x:Boolean\" x:Key=\"RightOperand\">[{0}]</InArgument>", rightVar));
                    sb.AppendLine(string.Format("              <OutArgument x:TypeArguments=\"x:Boolean\" x:Key=\"Result\">[{0}]</OutArgument>", outVar));
                    sb.AppendLine("            </mxswa:ActivityReference.Arguments>");
                    sb.AppendLine("          </mxswa:ActivityReference>");
                    currentLeft = outVar;
                }
            }

            int stepCounter = 1;

            // ConditionBranchStep2 (IF-THEN Branch) — matches Dynamics 365 v9 PBL Designer format exactly (no StepLabels on ConditionBranch)
            sb.AppendLine(string.Format("          <mxswa:ActivityReference AssemblyQualifiedName=\"Microsoft.Crm.Workflow.Activities.ConditionBranch, Microsoft.Crm.Workflow, Version={0}, Culture=neutral, PublicKeyToken=31bf3856ad364e35\" DisplayName=\"ConditionBranchStep2\">", ver));
            sb.AppendLine("            <mxswa:ActivityReference.Arguments>");
            sb.AppendLine("              <InArgument x:TypeArguments=\"x:Boolean\" x:Key=\"Condition\">[ConditionBranchStep2_condition]</InArgument>");
            sb.AppendLine("            </mxswa:ActivityReference.Arguments>");
            sb.AppendLine("            <mxswa:ActivityReference.Properties>");
            sb.AppendLine(string.Format("              <mxswa:ActivityReference x:Key=\"Then\" AssemblyQualifiedName=\"Microsoft.Crm.Workflow.Activities.Composite, Microsoft.Crm.Workflow, Version={0}, Culture=neutral, PublicKeyToken=31bf3856ad364e35\" DisplayName=\"ConditionBranchStep2\">", ver));
            sb.AppendLine("                <mxswa:ActivityReference.Properties>");
            sb.AppendLine("                  <sco:Collection x:TypeArguments=\"Variable\" x:Key=\"Variables\" />");
            sb.AppendLine("                  <sco:Collection x:TypeArguments=\"Activity\" x:Key=\"Activities\">");
            EmitXamlActionBranchActivities(sb, table, entityLogical, thenActions, ver, includeMcwcClientActivities, optionValueResolver, langLcid, ref stepCounter);
            sb.AppendLine("                  </sco:Collection>");
            sb.AppendLine("                </mxswa:ActivityReference.Properties>");
            sb.AppendLine("              </mxswa:ActivityReference>");
            sb.AppendLine("              <x:Null x:Key=\"Else\" />");
            sb.AppendLine("              <x:String x:Key=\"Description\">Condition</x:String>");
            sb.AppendLine("            </mxswa:ActivityReference.Properties>");
            sb.AppendLine("          </mxswa:ActivityReference>");

            // ConditionBranchStep3 (ELSE Branch) — matches native Dynamics 365 v9 PBL Designer pattern (EvaluateExpression Boolean "True" + Condition="[True]")
            if (hasElseBranch)
            {
                sb.AppendLine(string.Format("          <mxswa:ActivityReference AssemblyQualifiedName=\"Microsoft.Crm.Workflow.Activities.EvaluateExpression, Microsoft.Crm.Workflow, Version={0}, Culture=neutral, PublicKeyToken=31bf3856ad364e35\" DisplayName=\"EvaluateExpression\">", ver));
                sb.AppendLine("            <mxswa:ActivityReference.Arguments>");
                sb.AppendLine("              <InArgument x:TypeArguments=\"x:String\" x:Key=\"ExpressionOperator\">CreateCrmType</InArgument>");
                sb.AppendLine("              <InArgument x:TypeArguments=\"s:Object[]\" x:Key=\"Parameters\">[New Object() { Microsoft.Xrm.Sdk.Workflow.WorkflowPropertyType.Boolean, \"True\" }]</InArgument>");
                sb.AppendLine("              <InArgument x:TypeArguments=\"s:Type\" x:Key=\"TargetType\">");
                sb.AppendLine("                <mxswa:ReferenceLiteral x:TypeArguments=\"s:Type\" Value=\"x:Boolean\" />");
                sb.AppendLine("              </InArgument>");
                sb.AppendLine("              <OutArgument x:TypeArguments=\"x:Object\" x:Key=\"Result\">[ConditionBranchStep3_1]</OutArgument>");
                sb.AppendLine("            </mxswa:ActivityReference.Arguments>");
                sb.AppendLine("          </mxswa:ActivityReference>");
                sb.AppendLine(string.Format("          <mxswa:ActivityReference AssemblyQualifiedName=\"Microsoft.Crm.Workflow.Activities.ConditionBranch, Microsoft.Crm.Workflow, Version={0}, Culture=neutral, PublicKeyToken=31bf3856ad364e35\" DisplayName=\"ConditionBranchStep3\">", ver));
                sb.AppendLine("            <mxswa:ActivityReference.Arguments>");
                sb.AppendLine("              <InArgument x:TypeArguments=\"x:Boolean\" x:Key=\"Condition\">[True]</InArgument>");
                sb.AppendLine("            </mxswa:ActivityReference.Arguments>");
                sb.AppendLine("            <mxswa:ActivityReference.Properties>");
                sb.AppendLine(string.Format("              <mxswa:ActivityReference x:Key=\"Then\" AssemblyQualifiedName=\"Microsoft.Crm.Workflow.Activities.Composite, Microsoft.Crm.Workflow, Version={0}, Culture=neutral, PublicKeyToken=31bf3856ad364e35\" DisplayName=\"ConditionBranchStep3\">", ver));
                sb.AppendLine("                <mxswa:ActivityReference.Properties>");
                sb.AppendLine("                  <sco:Collection x:TypeArguments=\"Variable\" x:Key=\"Variables\" />");
                sb.AppendLine("                  <sco:Collection x:TypeArguments=\"Activity\" x:Key=\"Activities\">");
                EmitXamlActionBranchActivities(sb, table, entityLogical, effectiveElseActions, ver, includeMcwcClientActivities, optionValueResolver, langLcid, ref stepCounter);
                sb.AppendLine("                  </sco:Collection>");
                sb.AppendLine("                </mxswa:ActivityReference.Properties>");
                sb.AppendLine("              </mxswa:ActivityReference>");
                sb.AppendLine("              <x:Null x:Key=\"Else\" />");
                sb.AppendLine("              <x:String x:Key=\"Description\"></x:String>");
                sb.AppendLine("            </mxswa:ActivityReference.Properties>");
                sb.AppendLine("          </mxswa:ActivityReference>");
            }

            sb.AppendLine("        </sco:Collection>");
            sb.AppendLine("        <x:Boolean x:Key=\"ContainsElseBranch\">False</x:Boolean>");
            sb.AppendLine("      </mxswa:ActivityReference.Properties>");
            sb.AppendLine("    </mxswa:ActivityReference>");
            sb.AppendLine("  </mxswa:Workflow>");
            sb.AppendLine("</Activity>");

            return sb.ToString();
        }

        private static BusinessRuleActionContract CloneAndResolveActionTargets(TablePlan table, BusinessRuleActionContract act)
        {
            string aType = (act.ActionType ?? "").Trim().ToLowerInvariant();
            bool isSectionOrTab = aType.Contains("section") || aType.Contains("tab");

            var targets = new List<string>();
            if (!string.IsNullOrWhiteSpace(act.Target))
            {
                string r = isSectionOrTab ? act.Target.Trim() : ResolveFieldLogicalName(table, act.Target);
                if (!string.IsNullOrWhiteSpace(r)) targets.Add(r);
            }
            if (act.Targets != null)
            {
                foreach (var t in act.Targets)
                {
                    if (string.IsNullOrWhiteSpace(t)) continue;
                    string r = isSectionOrTab ? t.Trim() : ResolveFieldLogicalName(table, t);
                    if (!string.IsNullOrWhiteSpace(r) && !targets.Contains(r, StringComparer.OrdinalIgnoreCase))
                        targets.Add(r);
                }
            }

            return new BusinessRuleActionContract
            {
                ActionType = act.ActionType,
                Target = targets.Count > 0 ? targets[0] : (act.Target ?? ""),
                Targets = targets,
                Value = act.Value,
                Formula = act.Formula,
                ClearValueWhenHidden = act.ClearValueWhenHidden,
                NotificationLevel = act.NotificationLevel,
                Options = act.Options != null ? new List<string>(act.Options) : new List<string>()
            };
        }

        private static void EmitXamlActionBranchActivities(
            StringBuilder sb,
            TablePlan table,
            string entityLogical,
            List<BusinessRuleActionContract> actions,
            string ver,
            bool includeMcwcClientActivities,
            Func<string, string, string> optionValueResolver,
            int languageCode,
            ref int stepCounter)
        {
            int emittedCount = 0;

            if (includeMcwcClientActivities && actions != null)
            {
                foreach (var act in actions)
                {
                    if (act == null || string.IsNullOrWhiteSpace(act.ActionType)) continue;
                    string type = act.ActionType.Trim().ToLowerInvariant();

                    var targets = new List<string>();
                    if (!string.IsNullOrWhiteSpace(act.Target)) targets.Add(act.Target.Trim());
                    if (act.Targets != null)
                    {
                        foreach (var t in act.Targets)
                        {
                            if (!string.IsNullOrWhiteSpace(t) && !targets.Contains(t.Trim(), StringComparer.OrdinalIgnoreCase))
                                targets.Add(t.Trim());
                        }
                    }

                    foreach (var fld in targets)
                    {
                        if (string.IsNullOrWhiteSpace(fld)) continue;
                        int stepId = stepCounter++;

                        if (type == "show_field" || type == "show" || type == "hide_field" || type == "hide")
                        {
                            bool vis = type.StartsWith("show");
                            sb.AppendLine(string.Format("                    <Sequence DisplayName=\"SetVisibilityStep{0}\">", stepId));
                            sb.AppendLine(string.Format("                      <mcwc:SetVisibility ControlId=\"{0}\" ControlType=\"standard\" Entity=\"[InputEntities(&quot;primaryEntity&quot;)]\" EntityName=\"{1}\" IsVisible=\"{2}\" />",
                                EscapeXmlAttr(fld), EscapeXmlAttr(entityLogical), vis ? "True" : "False"));
                            sb.AppendLine("                    </Sequence>");
                            emittedCount++;
                        }
                        else if (type == "lock_field" || type == "lock" || type == "disable_field" ||
                                 type == "unlock_field" || type == "unlock" || type == "enable_field")
                        {
                            bool isReadOnly = type == "lock_field" || type == "lock" || type == "disable_field";
                            sb.AppendLine(string.Format("                    <Sequence DisplayName=\"SetDisplayModeStep{0}\">", stepId));
                            sb.AppendLine(string.Format("                      <mcwc:SetDisplayMode ControlId=\"{0}\" ControlType=\"standard\" Entity=\"[InputEntities(&quot;primaryEntity&quot;)]\" EntityName=\"{1}\" IsReadOnly=\"{2}\" />",
                                EscapeXmlAttr(fld), EscapeXmlAttr(entityLogical), isReadOnly ? "True" : "False"));
                            sb.AppendLine("                    </Sequence>");
                            emittedCount++;
                        }
                        else if (type == "set_required" || type == "require_field" || type == "required" ||
                                 type == "set_optional" || type == "optional" || type == "set_recommended")
                        {
                            string reqLvl = (type == "set_optional" || type == "optional") ? "None" : "Required";
                            var attr = FindAttribute(table, fld);
                            string dispName = (attr != null && !string.IsNullOrWhiteSpace(attr.DisplayName)) ? attr.DisplayName : fld;
                            sb.AppendLine(string.Format("                    <Sequence DisplayName=\"SetFieldRequiredLevelStep{0}\">", stepId));
                            sb.AppendLine(string.Format("                      <Assign x:TypeArguments=\"mxs:Entity\" To=\"[CreatedEntities(&quot;primaryEntity#Temp&quot;)]\" Value=\"[New Entity(&quot;{0}&quot;)]\" />", EscapeXmlAttr(entityLogical)));
                            sb.AppendLine("                      <Assign x:TypeArguments=\"s:Guid\" To=\"[CreatedEntities(&quot;primaryEntity#Temp&quot;).Id]\" Value=\"[InputEntities(&quot;primaryEntity&quot;).Id]\" />");
                            sb.AppendLine(string.Format("                      <mcwc:SetFieldRequiredLevel ControlId=\"{0}\" ControlType=\"standard\" DisplayName=\"{1}\" Entity=\"[InputEntities(&quot;primaryEntity&quot;)]\" EntityName=\"{2}\" RequiredLevel=\"{3}\" />",
                                EscapeXmlAttr(fld), EscapeXmlAttr(dispName), EscapeXmlAttr(entityLogical), reqLvl));
                            sb.AppendLine("                    </Sequence>");
                            emittedCount++;
                        }
                        else if (type == "set_field_value" || type == "set_value")
                        {
                            string crmPropType, resolvedLiteral, crmTypeTag, dotNetType;
                            ResolveCrmWorkflowPropertyType(table, fld, act.Value ?? "", "Equal", optionValueResolver, out crmPropType, out resolvedLiteral, out crmTypeTag, out dotNetType);
                            bool isOpt = crmPropType.EndsWith("OptionSetValue", StringComparison.Ordinal);
                            string valParamsExpr = isOpt
                                ? string.Format("[New Object() {{ {0}, \"{1}\", \"{2}\" }}]", crmPropType, EscapeXmlAttr(resolvedLiteral), crmTypeTag)
                                : string.Format("[New Object() {{ {0}, \"{1}\" }}]", crmPropType, EscapeXmlAttr(resolvedLiteral));

                            sb.AppendLine(string.Format("                    <Sequence DisplayName=\"SetAttributeValueStep{0}\">", stepId));
                            sb.AppendLine("                      <Sequence.Variables>");
                            sb.AppendLine(string.Format("                        <Variable x:TypeArguments=\"x:Object\" Name=\"SetAttributeValueStep{0}_1\" />", stepId));
                            sb.AppendLine("                      </Sequence.Variables>");
                            sb.AppendLine(string.Format("                      <Assign x:TypeArguments=\"mxs:Entity\" To=\"[CreatedEntities(&quot;primaryEntity#Temp&quot;)]\" Value=\"[New Entity(&quot;{0}&quot;)]\" />", EscapeXmlAttr(entityLogical)));
                            sb.AppendLine("                      <Assign x:TypeArguments=\"s:Guid\" To=\"[CreatedEntities(&quot;primaryEntity#Temp&quot;).Id]\" Value=\"[InputEntities(&quot;primaryEntity&quot;).Id]\" />");
                            sb.AppendLine(string.Format("                      <mxswa:ActivityReference AssemblyQualifiedName=\"Microsoft.Crm.Workflow.Activities.EvaluateExpression, Microsoft.Crm.Workflow, Version={0}, Culture=neutral, PublicKeyToken=31bf3856ad364e35\" DisplayName=\"EvaluateExpression\">", ver));
                            sb.AppendLine("                        <mxswa:ActivityReference.Arguments>");
                            sb.AppendLine("                          <InArgument x:TypeArguments=\"x:String\" x:Key=\"ExpressionOperator\">CreateCrmType</InArgument>");
                            sb.AppendLine(string.Format("                          <InArgument x:TypeArguments=\"s:Object[]\" x:Key=\"Parameters\">{0}</InArgument>", valParamsExpr));
                            sb.AppendLine("                          <InArgument x:TypeArguments=\"s:Type\" x:Key=\"TargetType\">");
                            sb.AppendLine(string.Format("                            <mxswa:ReferenceLiteral x:TypeArguments=\"s:Type\" Value=\"{0}\" />", dotNetType));
                            sb.AppendLine("                          </InArgument>");
                            sb.AppendLine(string.Format("                          <OutArgument x:TypeArguments=\"x:Object\" x:Key=\"Result\">[SetAttributeValueStep{0}_1]</OutArgument>", stepId));
                            sb.AppendLine("                        </mxswa:ActivityReference.Arguments>");
                            sb.AppendLine("                      </mxswa:ActivityReference>");
                            sb.AppendLine(string.Format("                      <mxswa:SetEntityProperty Attribute=\"{0}\" Entity=\"[CreatedEntities(&quot;primaryEntity#Temp&quot;)]\" EntityName=\"{1}\" Value=\"[SetAttributeValueStep{2}_1]\">",
                                EscapeXmlAttr(fld), EscapeXmlAttr(entityLogical), stepId));
                            sb.AppendLine("                        <mxswa:SetEntityProperty.TargetType>");
                            sb.AppendLine("                          <InArgument x:TypeArguments=\"s:Type\">");
                            sb.AppendLine(string.Format("                            <mxswa:ReferenceLiteral x:TypeArguments=\"s:Type\" Value=\"{0}\" />", dotNetType));
                            sb.AppendLine("                          </InArgument>");
                            sb.AppendLine("                        </mxswa:SetEntityProperty.TargetType>");
                            sb.AppendLine("                      </mxswa:SetEntityProperty>");
                            sb.AppendLine(string.Format("                      <mcwc:SetAttributeValue DisplayName=\"SetAttributeValueStep{0}\" Entity=\"[CreatedEntities(&quot;primaryEntity#Temp&quot;)]\" EntityName=\"{1}\" />",
                                stepId, EscapeXmlAttr(entityLogical)));
                            sb.AppendLine("                      <Assign x:TypeArguments=\"mxs:Entity\" To=\"[InputEntities(&quot;primaryEntity&quot;)]\" Value=\"[CreatedEntities(&quot;primaryEntity#Temp&quot;)]\" />");
                            sb.AppendLine("                    </Sequence>");
                            emittedCount++;
                        }
                        else if (type == "show_error" || type == "set_notification")
                        {
                            string msg = !string.IsNullOrWhiteSpace(act.Value) ? act.Value : "Validation error";
                            sb.AppendLine(string.Format("                    <Sequence DisplayName=\"SetMessageStep{0}\">", stepId));
                            sb.AppendLine(string.Format("                      <mcwc:SetMessage ControlId=\"{0}\" Entity=\"[InputEntities(&quot;primaryEntity&quot;)]\" EntityName=\"{1}\" Level=\"[Nothing]\">",
                                EscapeXmlAttr(fld), EscapeXmlAttr(entityLogical)));
                            sb.AppendLine("                        <mcwc:SetMessage.StepLabels>");
                            sb.AppendLine(string.Format("                          <mcwo:StepLabel Description=\"{0}\" LabelId=\"{1}\" LanguageCode=\"{2}\" />",
                                EscapeXmlAttr(msg), Guid.NewGuid().ToString(), languageCode > 0 ? languageCode : 1033));
                            sb.AppendLine("                        </mcwc:SetMessage.StepLabels>");
                            sb.AppendLine("                      </mcwc:SetMessage>");
                            sb.AppendLine("                    </Sequence>");
                            emittedCount++;
                        }
                    }
                }
            }

            if (emittedCount == 0)
            {
                int fallbackId = stepCounter++;
                sb.AppendLine(string.Format("                    <Sequence DisplayName=\"SetVisibilityStep{0}\">", fallbackId));
                sb.AppendLine(string.Format("                      <Assign x:TypeArguments=\"mxs:Entity\" To=\"[CreatedEntities(&quot;primaryEntity#Temp&quot;)]\" Value=\"[New Entity(&quot;{0}&quot;)]\" />", EscapeXmlAttr(entityLogical)));
                sb.AppendLine("                      <Assign x:TypeArguments=\"s:Guid\" To=\"[CreatedEntities(&quot;primaryEntity#Temp&quot;).Id]\" Value=\"[InputEntities(&quot;primaryEntity&quot;).Id]\" />");
                sb.AppendLine("                    </Sequence>");
            }
        }

        private static string MapOperatorToXamlConditionOperator(string rawOp)
        {
            if (string.IsNullOrWhiteSpace(rawOp)) return "Equal";
            string s = rawOp.Trim().ToLowerInvariant().Replace("_", "-");
            if (s == "eq" || s == "equals" || s == "==" || s == "=" || s == "in") return "Equal";
            if (s == "ne" || s == "not-equals" || s == "!=" || s == "<>" || s == "not-in") return "NotEqual";
            if (s == "gt" || s == "greater-than" || s == ">") return "GreaterThan";
            if (s == "ge" || s == "greater-or-equal" || s == "greater-than-or-equal" || s == ">=") return "GreaterEqual";
            if (s == "lt" || s == "less-than" || s == "<") return "LessThan";
            if (s == "le" || s == "less-or-equal" || s == "less-than-or-equal" || s == "<=") return "LessEqual";
            if (s == "null" || s == "is-null" || s == "empty") return "Null";
            if (s == "not-null" || s == "is-not-null" || s == "not-empty" || s == "filled") return "NotNull";
            if (s == "contains" || s == "like") return "Contains";
            if (s == "not-contains" || s == "not-like") return "DoesNotContain";
            if (s == "begins-with" || s == "startswith") return "BeginsWith";
            if (s == "ends-with" || s == "endswith") return "EndsWith";
            return "Equal";
        }

        private static void ResolveCrmWorkflowPropertyType(
            TablePlan table,
            string fieldLogical,
            string rawVal,
            string xamlOperator,
            Func<string, string, string> optionValueResolver,
            out string crmPropType,
            out string resolvedLiteral,
            out string crmTypeTag,
            out string dotNetType)
        {
            AttributePlan attr = FindAttribute(table, fieldLogical);
            string dt = (attr != null && !string.IsNullOrWhiteSpace(attr.DataType))
                ? attr.DataType.Trim().ToLowerInvariant()
                : "";
            string cleanVal = (rawVal ?? "").Trim();

            if (dt == "wholenumber" || dt == "integer" || dt == "int")
            {
                crmPropType = "Microsoft.Xrm.Sdk.Workflow.WorkflowPropertyType.Integer";
                crmTypeTag = "Number";
                dotNetType = "x:Int32";
                int iv;
                resolvedLiteral = int.TryParse(cleanVal, NumberStyles.Any, CultureInfo.InvariantCulture, out iv)
                    ? iv.ToString(CultureInfo.InvariantCulture)
                    : "0";
                return;
            }
            if (dt == "decimal")
            {
                crmPropType = "Microsoft.Xrm.Sdk.Workflow.WorkflowPropertyType.Decimal";
                crmTypeTag = "Number";
                dotNetType = "x:Decimal";
                decimal dv;
                resolvedLiteral = decimal.TryParse(cleanVal, NumberStyles.Any, CultureInfo.InvariantCulture, out dv)
                    ? dv.ToString(CultureInfo.InvariantCulture)
                    : "0";
                return;
            }
            if (dt == "float" || dt == "double")
            {
                crmPropType = "Microsoft.Xrm.Sdk.Workflow.WorkflowPropertyType.Float";
                crmTypeTag = "Number";
                dotNetType = "x:Double";
                double fv;
                resolvedLiteral = double.TryParse(cleanVal, NumberStyles.Any, CultureInfo.InvariantCulture, out fv)
                    ? fv.ToString(CultureInfo.InvariantCulture)
                    : "0";
                return;
            }
            if (dt == "money" || dt == "currency")
            {
                crmPropType = "Microsoft.Xrm.Sdk.Workflow.WorkflowPropertyType.Money";
                crmTypeTag = "Money";
                dotNetType = "mxs:Money";
                decimal mv;
                resolvedLiteral = decimal.TryParse(cleanVal, NumberStyles.Any, CultureInfo.InvariantCulture, out mv)
                    ? mv.ToString(CultureInfo.InvariantCulture)
                    : "0";
                return;
            }
            if (dt == "choice" || dt == "optionset" || dt == "picklist")
            {
                crmPropType = "Microsoft.Xrm.Sdk.Workflow.WorkflowPropertyType.OptionSetValue";
                crmTypeTag = "Picklist";
                dotNetType = "mxs:OptionSetValue";
                string optVal = ResolveFilterValueForColumn(table, fieldLogical, cleanVal, optionValueResolver);
                int ov;
                resolvedLiteral = int.TryParse(optVal, NumberStyles.Any, CultureInfo.InvariantCulture, out ov)
                    ? ov.ToString(CultureInfo.InvariantCulture)
                    : "100000000";
                return;
            }
            if (dt == "boolean" || dt == "twooptions" || dt == "bit")
            {
                crmPropType = "Microsoft.Xrm.Sdk.Workflow.WorkflowPropertyType.Boolean";
                crmTypeTag = "Bit";
                dotNetType = "x:Boolean";
                string low = cleanVal.ToLowerInvariant();
                resolvedLiteral = (low == "true" || low == "1" || low == "oui" || low == "yes") ? "1" : "0";
                return;
            }
            if (dt == "datetime" || dt == "date")
            {
                crmPropType = "Microsoft.Xrm.Sdk.Workflow.WorkflowPropertyType.DateTime";
                crmTypeTag = "DateTime";
                dotNetType = "s:DateTime";
                resolvedLiteral = NormalizeDateValue(cleanVal);
                return;
            }

            // If attribute metadata wasn't found or is generic, infer numeric type when operator is numeric and value parses as number
            int inferredInt;
            if (string.IsNullOrEmpty(dt) &&
                (xamlOperator == "GreaterEqual" || xamlOperator == "GreaterThan" || xamlOperator == "LessEqual" || xamlOperator == "LessThan") &&
                int.TryParse(cleanVal, NumberStyles.Integer, CultureInfo.InvariantCulture, out inferredInt))
            {
                crmPropType = "Microsoft.Xrm.Sdk.Workflow.WorkflowPropertyType.Integer";
                crmTypeTag = "Number";
                dotNetType = "x:Int32";
                resolvedLiteral = inferredInt.ToString(CultureInfo.InvariantCulture);
                return;
            }

            crmPropType = "Microsoft.Xrm.Sdk.Workflow.WorkflowPropertyType.String";
            crmTypeTag = "String";
            dotNetType = "x:String";
            resolvedLiteral = cleanVal;
        }

        private static string EscapeXmlAttr(string val)
        {
            if (string.IsNullOrEmpty(val)) return string.Empty;
            return System.Security.SecurityElement.Escape(val) ?? string.Empty;
        }

        /// <summary>
        /// Reconstructs an AtomicOperationContract from a BusinessRulePlan (via RawMetaJson or RawXaml)
        /// so Delta Deployment can re-synthesize or re-deploy native Dataverse Business Rules cleanly.
        /// </summary>
        public static AtomicOperationContract BuildContractFromBusinessRulePlan(TablePlan table, BusinessRulePlan brPlan)
        {
            var contract = new AtomicOperationContract
            {
                Op = "upsert_business_rule",
                RuleId = brPlan != null ? brPlan.RuleId : string.Empty,
                RuleName = brPlan != null ? brPlan.Name : string.Empty,
                DisplayName = brPlan != null ? brPlan.Name : string.Empty,
                Description = brPlan != null ? brPlan.Description : string.Empty,
                LogicalGroup = brPlan != null && !string.IsNullOrWhiteSpace(brPlan.LogicalOperator) ? brPlan.LogicalOperator : "and"
            };
            if (brPlan == null) return contract;

            if (!string.IsNullOrWhiteSpace(brPlan.RawMetaJson))
            {
                try
                {
                    var dict = JsonConvert.DeserializeObject<Dictionary<string, object>>(brPlan.RawMetaJson);
                    if (dict != null)
                    {
                        if (dict.ContainsKey("ruleId") && dict["ruleId"] != null) contract.RuleId = Convert.ToString(dict["ruleId"]);
                        if (dict.ContainsKey("name") && dict["name"] != null) contract.RuleName = Convert.ToString(dict["name"]);
                        if (dict.ContainsKey("logicalOperator") && dict["logicalOperator"] != null) contract.LogicalGroup = Convert.ToString(dict["logicalOperator"]);
                        if (dict.ContainsKey("ruleConditions") && dict["ruleConditions"] != null)
                        {
                            var conds = JsonConvert.DeserializeObject<List<BusinessRuleConditionContract>>(dict["ruleConditions"].ToString());
                            if (conds != null) contract.RuleConditions = conds;
                        }
                        if (dict.ContainsKey("thenActions") && dict["thenActions"] != null)
                        {
                            var thens = JsonConvert.DeserializeObject<List<BusinessRuleActionContract>>(dict["thenActions"].ToString());
                            if (thens != null) contract.ThenActions = thens;
                        }
                        if (dict.ContainsKey("elseActions") && dict["elseActions"] != null)
                        {
                            var elses = JsonConvert.DeserializeObject<List<BusinessRuleActionContract>>(dict["elseActions"].ToString());
                            if (elses != null) contract.ElseActions = elses;
                        }
                        if (contract.RuleConditions.Count > 0 || contract.ThenActions.Count > 0)
                            return contract;
                    }
                }
                catch { }
            }

            if (!string.IsNullOrWhiteSpace(brPlan.RawXaml))
            {
                try
                {
                    XDocument xdoc = XDocument.Parse(brPlan.RawXaml);
                    var attrFields = xdoc.Descendants()
                        .Where(e => e.Name.LocalName == "GetEntityProperty")
                        .Select(gp => (string)gp.Attribute("Attribute"))
                        .Where(a => !string.IsNullOrWhiteSpace(a))
                        .ToList();

                    var evalConds = xdoc.Descendants()
                        .Where(e => e.Name.LocalName == "ActivityReference" &&
                                    ((string)e.Attribute("DisplayName") == "EvaluateCondition" ||
                                     ((string)e.Attribute("AssemblyQualifiedName") ?? "").Contains("EvaluateCondition")))
                        .ToList();

                    var evalExprs = xdoc.Descendants()
                        .Where(e => e.Name.LocalName == "ActivityReference" &&
                                    ((string)e.Attribute("DisplayName") == "EvaluateExpression" ||
                                     ((string)e.Attribute("AssemblyQualifiedName") ?? "").Contains("EvaluateExpression")))
                        .ToList();

                    for (int i = 0; i < evalConds.Count; i++)
                    {
                        string condOp = evalConds[i].Descendants()
                            .Where(a => a.Name.LocalName == "InArgument" && (string)a.Attribute(XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml")) == "ConditionOperator")
                            .Select(a => a.Value.Trim())
                            .FirstOrDefault() ?? "Equal";

                        string fieldName = i < attrFields.Count ? attrFields[i] : (attrFields.FirstOrDefault() ?? "");
                        string literalVal = "";
                        if (i < evalExprs.Count)
                        {
                            string paramExpr = evalExprs[i].Descendants()
                                .Where(a => a.Name.LocalName == "InArgument")
                                .Select(a => a.Value)
                                .FirstOrDefault(v => v != null && v.Contains("WorkflowPropertyType")) ?? "";
                            Match qm = Regex.Match(paramExpr, "\"([^\"]*)\"");
                            if (qm.Success) literalVal = qm.Groups[1].Value;
                        }

                        if (!string.IsNullOrWhiteSpace(fieldName))
                        {
                            string shortOp = "eq";
                            if (condOp == "GreaterEqual") shortOp = "ge";
                            else if (condOp == "GreaterThan") shortOp = "gt";
                            else if (condOp == "LessEqual") shortOp = "le";
                            else if (condOp == "LessThan") shortOp = "lt";
                            else if (condOp == "NotEqual") shortOp = "ne";
                            else if (condOp == "Null") shortOp = "null";
                            else if (condOp == "NotNull") shortOp = "not-null";
                            else if (condOp == "Contains") shortOp = "contains";
                            else if (condOp == "BeginsWith") shortOp = "begins-with";

                            contract.RuleConditions.Add(new BusinessRuleConditionContract
                            {
                                Field = fieldName,
                                Operator = shortOp,
                                Value = literalVal,
                                Values = !string.IsNullOrEmpty(literalVal) ? new List<string> { literalVal } : new List<string>()
                            });
                        }
                    }

                    var branches = xdoc.Descendants()
                        .Where(e => e.Name.LocalName == "ActivityReference" &&
                                    (((string)e.Attribute("AssemblyQualifiedName") ?? "").Contains("ConditionBranch")))
                        .ToList();

                    for (int bIdx = 0; bIdx < branches.Count; bIdx++)
                    {
                        var targetList = (bIdx == 0) ? contract.ThenActions : contract.ElseActions;
                        foreach (var child in branches[bIdx].Descendants())
                        {
                            string local = child.Name.LocalName;
                            string cid = (string)child.Attribute("ControlId") ?? "";
                            if (string.IsNullOrWhiteSpace(cid)) continue;

                            if (local == "SetVisibility")
                            {
                                bool isVis = string.Equals((string)child.Attribute("IsVisible"), "True", StringComparison.OrdinalIgnoreCase);
                                targetList.Add(new BusinessRuleActionContract { ActionType = isVis ? "show_field" : "hide_field", Target = cid });
                            }
                            else if (local == "SetDisplayMode")
                            {
                                bool ro = string.Equals((string)child.Attribute("IsReadOnly"), "True", StringComparison.OrdinalIgnoreCase);
                                targetList.Add(new BusinessRuleActionContract { ActionType = ro ? "lock_field" : "unlock_field", Target = cid });
                            }
                            else if (local == "SetFieldRequiredLevel")
                            {
                                string req = (string)child.Attribute("RequiredLevel") ?? "Required";
                                targetList.Add(new BusinessRuleActionContract
                                {
                                    ActionType = string.Equals(req, "Required", StringComparison.OrdinalIgnoreCase) ? "set_required" : "set_optional",
                                    Target = cid
                                });
                            }
                            else if (local == "SetMessage")
                            {
                                string msg = (string)child.Attribute("ErrorMessage") ?? "";
                                targetList.Add(new BusinessRuleActionContract { ActionType = "show_error", Target = cid, Value = msg });
                            }
                        }
                    }
                }
                catch { }
            }

            return contract;
        }

        /// <summary>
        /// Parses a live Dataverse workflow (category = 2 Business Rule or category = 4 BPF) entity
        /// into a structured BusinessRulePlan by inspecting both @BR_META in description and the WF4 XAML body.
        /// </summary>
        public static BusinessRulePlan ParseBusinessRuleFromWorkflowEntity(
            TablePlan table,
            string wfName,
            string wfDescription,
            string wfXaml,
            Guid wfId,
            int category)
        {
            string name = !string.IsNullOrWhiteSpace(wfName) ? wfName.Trim() : "Business Rule";
            string desc = wfDescription ?? string.Empty;
            string ruleId = "wf_" + (wfId != Guid.Empty ? wfId.ToString("N").Substring(0, 8) : SanitizeIdentifier(name));

            Match bracketIdMatch = Regex.Match(desc, @"\[((?:br|rule)_[a-zA-Z0-9_]+)\]\s*$");
            if (bracketIdMatch.Success)
            {
                ruleId = bracketIdMatch.Groups[1].Value;
            }

            // 1. Check if description contains embedded @BR_META:{...}
            Match metaMatch = Regex.Match(desc, @"@BR_META:(\{[^\r\n]+\})");
            if (metaMatch.Success)
            {
                string json = metaMatch.Groups[1].Value;
                try
                {
                    var dict = JsonConvert.DeserializeObject<Dictionary<string, object>>(json);
                    if (dict != null)
                    {
                        string rId = dict.ContainsKey("ruleId") ? Convert.ToString(dict["ruleId"]) : ruleId;
                        string lOp = dict.ContainsKey("logicalOperator") ? Convert.ToString(dict["logicalOperator"]) : "and";
                        string cSum = dict.ContainsKey("conditionsSummary") ? Convert.ToString(dict["conditionsSummary"]) : "";
                        string tSum = dict.ContainsKey("thenActionsSummary") ? Convert.ToString(dict["thenActionsSummary"]) : "";
                        string eSum = dict.ContainsKey("elseActionsSummary") ? Convert.ToString(dict["elseActionsSummary"]) : "";
                        var trigList = new List<string>();
                        if (dict.ContainsKey("triggerFields") && dict["triggerFields"] is Newtonsoft.Json.Linq.JArray)
                        {
                            foreach (var tok in (Newtonsoft.Json.Linq.JArray)dict["triggerFields"])
                            {
                                string tf = tok.ToString();
                                if (!string.IsNullOrWhiteSpace(tf)) trigList.Add(tf);
                            }
                        }

                        return new BusinessRulePlan
                        {
                            RuleId = !string.IsNullOrWhiteSpace(rId) ? rId : ruleId,
                            Name = name,
                            LogicalOperator = lOp,
                            TriggerFields = trigList,
                            ConditionsSummary = cSum,
                            ThenActionsSummary = tSum,
                            ElseActionsSummary = eSum,
                            Description = string.Format("WHEN {0} THEN [{1}]{2}",
                                cSum, tSum, !string.IsNullOrWhiteSpace(eSum) ? (" ELSE [" + eSum + "]") : ""),
                            RawMetaJson = json,
                            RawXaml = wfXaml ?? string.Empty,
                            IsNativeWorkflow = true,
                            WorkflowId = wfId,
                            Action = ComponentAction.Unchanged
                        };
                    }
                }
                catch { }
            }

            // 2. Parse native WF4 XAML directly (for Business Rules created in the Power Apps / Dynamics designer or deployed via XAML)
            var triggerFields = new List<string>();
            var condParts = new List<string>();
            var thenParts = new List<string>();
            var elseParts = new List<string>();

            if (!string.IsNullOrWhiteSpace(wfXaml))
            {
                try
                {
                    XDocument xdoc = XDocument.Parse(wfXaml);

                    // Extract trigger fields from GetEntityProperty
                    var getProps = xdoc.Descendants().Where(e => e.Name.LocalName == "GetEntityProperty").ToList();
                    foreach (var gp in getProps)
                    {
                        string attr = (string)gp.Attribute("Attribute");
                        if (!string.IsNullOrWhiteSpace(attr) && !triggerFields.Contains(attr, StringComparer.OrdinalIgnoreCase))
                        {
                            triggerFields.Add(attr);
                        }
                    }

                    // Extract condition operators and literal parameters
                    var evalConds = xdoc.Descendants()
                        .Where(e => e.Name.LocalName == "ActivityReference" &&
                                    ((string)e.Attribute("DisplayName") == "EvaluateCondition" ||
                                     ((string)e.Attribute("AssemblyQualifiedName") ?? "").Contains("EvaluateCondition")))
                        .ToList();

                    var evalExprs = xdoc.Descendants()
                        .Where(e => e.Name.LocalName == "ActivityReference" &&
                                    ((string)e.Attribute("DisplayName") == "EvaluateExpression" ||
                                     ((string)e.Attribute("AssemblyQualifiedName") ?? "").Contains("EvaluateExpression")))
                        .ToList();

                    for (int i = 0; i < evalConds.Count; i++)
                    {
                        var ec = evalConds[i];
                        string condOp = ec.Descendants()
                            .Where(a => a.Name.LocalName == "InArgument" && (string)a.Attribute(XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml")) == "ConditionOperator")
                            .Select(a => a.Value.Trim())
                            .FirstOrDefault() ?? "Equal";

                        string fieldName = i < triggerFields.Count ? triggerFields[i] : (triggerFields.FirstOrDefault() ?? "field");
                        string literalVal = "";
                        if (i < evalExprs.Count)
                        {
                            string paramExpr = evalExprs[i].Descendants()
                                .Where(a => a.Name.LocalName == "InArgument")
                                .Select(a => a.Value)
                                .FirstOrDefault(v => v != null && v.Contains("WorkflowPropertyType")) ?? "";
                            Match qm = Regex.Match(paramExpr, "\"([^\"]*)\"");
                            if (qm.Success) literalVal = qm.Groups[1].Value;
                        }

                        condParts.Add(!string.IsNullOrEmpty(literalVal)
                            ? string.Format("{0} {1} [{2}]", fieldName, condOp, literalVal)
                            : string.Format("{0} {1}", fieldName, condOp));
                    }

                    // Extract client actions from ConditionBranchStep2 (Then) and ConditionBranchStep3 (Else)
                    var branches = xdoc.Descendants()
                        .Where(e => e.Name.LocalName == "ActivityReference" &&
                                    (((string)e.Attribute("AssemblyQualifiedName") ?? "").Contains("ConditionBranch")))
                        .ToList();

                    for (int bIdx = 0; bIdx < branches.Count; bIdx++)
                    {
                        var targetList = (bIdx == 0) ? thenParts : elseParts;
                        foreach (var child in branches[bIdx].Descendants())
                        {
                            string local = child.Name.LocalName;
                            if (local == "SetVisibility")
                            {
                                string cid = (string)child.Attribute("ControlId") ?? "";
                                bool isVis = string.Equals((string)child.Attribute("IsVisible"), "True", StringComparison.OrdinalIgnoreCase);
                                targetList.Add(string.Format("{0}({1})", isVis ? "show_field" : "hide_field", cid));
                            }
                            else if (local == "SetDisplayMode")
                            {
                                string cid = (string)child.Attribute("ControlId") ?? "";
                                bool ro = string.Equals((string)child.Attribute("IsReadOnly"), "True", StringComparison.OrdinalIgnoreCase);
                                targetList.Add(string.Format("{0}({1})", ro ? "lock_field" : "unlock_field", cid));
                            }
                            else if (local == "SetFieldRequiredLevel")
                            {
                                string cid = (string)child.Attribute("ControlId") ?? "";
                                string req = (string)child.Attribute("RequiredLevel") ?? "Required";
                                targetList.Add(string.Format("{0}({1})", string.Equals(req, "Required", StringComparison.OrdinalIgnoreCase) ? "set_required" : "set_optional", cid));
                            }
                            else if (local == "SetAttributeValue")
                            {
                                string cid = (string)child.Attribute("ControlId") ?? "";
                                if (string.IsNullOrWhiteSpace(cid) && child.Parent != null)
                                {
                                    var setProp = child.Parent.Descendants().FirstOrDefault(x => x.Name.LocalName == "SetEntityProperty");
                                    if (setProp != null) cid = (string)setProp.Attribute("Attribute") ?? "";
                                }
                                targetList.Add(string.Format("set_field_value({0})", cid));
                            }
                            else if (local == "SetMessage")
                            {
                                string cid = (string)child.Attribute("ControlId") ?? "";
                                string msg = (string)child.Attribute("ErrorMessage") ?? "";
                                if (string.IsNullOrWhiteSpace(msg))
                                {
                                    var lbl = child.Descendants().FirstOrDefault(x => x.Name.LocalName == "StepLabel");
                                    if (lbl != null) msg = (string)lbl.Attribute("Description") ?? "";
                                }
                                targetList.Add(string.Format("show_error({0} -> '{1}')", cid, msg));
                            }
                        }
                    }
                }
                catch { }
            }

            string cSummary = condParts.Count > 0 ? string.Join(" AND ", condParts) : "Condition";
            string tSummary = thenParts.Count > 0 ? string.Join("; ", thenParts) : "Action";
            string eSummary = elseParts.Count > 0 ? string.Join("; ", elseParts) : "";

            string cleanDesc = !string.IsNullOrWhiteSpace(desc)
                ? desc
                : (category == 4
                    ? "Active Business Process Flow (BPF)"
                    : string.Format("WHEN {0} THEN [{1}]{2}",
                        cSummary, tSummary, !string.IsNullOrEmpty(eSummary) ? (" ELSE [" + eSummary + "]") : ""));

            return new BusinessRulePlan
            {
                RuleId = ruleId,
                Name = name,
                Description = cleanDesc,
                LogicalOperator = "and",
                TriggerFields = triggerFields,
                ConditionsSummary = cSummary,
                ThenActionsSummary = tSummary,
                ElseActionsSummary = eSummary,
                RawXaml = wfXaml ?? string.Empty,
                IsNativeWorkflow = true,
                WorkflowId = wfId,
                Action = ComponentAction.Unchanged
            };
        }
    }
}

