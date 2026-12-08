using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using DataverseAI.TextToSolution.AppCode.Models;
using DataverseAI.TextToSolution.AppCode.Models.Modification;
using DataverseAI.TextToSolution.AppCode.Models.Modification.Contracts;
using DataverseAI.TextToSolution.AppCode.Services.Modification;
using DataverseAI.TextToSolution.AppCode.Helpers;

namespace DataverseAI.TextToSolution.AppCode.Services
{
    public class AiService
    {
        private static readonly HttpClient HttpClient = new HttpClient
        {
            Timeout = TimeSpan.FromMinutes(3)
        };

        public async Task<SolutionPlan> GenerateSolutionAsync(string userPrompt, PluginSettings settings)
        {
            if (settings == null) throw new ArgumentNullException("settings");
            if (string.IsNullOrWhiteSpace(userPrompt)) throw new ArgumentException("Prompt cannot be empty.", "userPrompt");
            if (string.Equals(settings.AiProvider, "Claude", StringComparison.OrdinalIgnoreCase))
            {
                return await GenerateWithClaudeAsync(userPrompt, settings);
            }
            else
            {
                return await GenerateWithGeminiAsync(userPrompt, settings);
            }
        }

        public async Task<SolutionPlan> GenerateEnterpriseSolutionAsync(
            string userPrompt, 
            PluginSettings settings, 
            Action<string, int, int> progressCallback = null)
        {
            if (settings == null) throw new ArgumentNullException("settings");
            if (string.IsNullOrWhiteSpace(userPrompt)) throw new ArgumentException("Prompt cannot be empty.", "userPrompt");
            if (string.Equals(settings.AiProvider, "Claude", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(settings.ClaudeApiKey))
                    throw new InvalidOperationException("Claude API Key is not set. Please open Settings and enter your Anthropic API key.");
            }
            else
            {
                if (string.IsNullOrWhiteSpace(settings.GeminiApiKey))
                    throw new InvalidOperationException("Gemini API Key is not set. Please open Settings and enter your Google AI Studio API key.");
            }

            // Phase 1: CEO Agent (Architecture Manifest Planning)
            if (progressCallback != null)
            {
                progressCallback("CEO Agent: Analyzing requirements & formulating master table manifest...", 0, 1);
            }

            string ceoPrompt = PromptTemplates.GetCeoManifestPrompt(settings.DefaultPublisherPrefix);
            string ceoRaw;

            if (string.Equals(settings.AiProvider, "Claude", StringComparison.OrdinalIgnoreCase))
            {
                ceoRaw = await CallClaudeRawAsync(userPrompt, ceoPrompt, settings);
            }
            else
            {
                ceoRaw = await CallGeminiRawAsync(ceoPrompt + "\n\nENTERPRISE SPECIFICATION REQUIREMENTS:\n" + userPrompt, settings, 0.2, null, true);
            }

            SolutionManifest manifest = null;
            bool fallbackNeeded = false;
            try
            {
                manifest = SchemaJsonParser.ParseManifest(ceoRaw);
            }
            catch
            {
                fallbackNeeded = true;
            }

            if (fallbackNeeded || manifest == null || manifest.Tables == null || manifest.Tables.Count == 0)
            {
                if (progressCallback != null)
                {
                    progressCallback("Notice: Falling back to single-shot architecture generator...", 0, 1);
                }
                return await GenerateSolutionAsync(userPrompt, settings);
            }

            // Phase 2: Initialize Master Plan
            var masterPlan = new SolutionPlan
            {
                Solution = manifest.Solution ?? new SolutionMetadataPlan(),
                Summary = manifest.Summary,
                Recommendations = manifest.Recommendations
            };

            string effectivePrefix = string.IsNullOrWhiteSpace(masterPlan.Solution.PublisherPrefix)
                ? (string.IsNullOrWhiteSpace(settings.DefaultPublisherPrefix) ? "ai" : settings.DefaultPublisherPrefix.Trim())
                : masterPlan.Solution.PublisherPrefix.Trim();

            int totalTables = manifest.Tables.Count;

            // Phase 3: Workers Deep Table Generation + C# Lego Assembly
            for (int i = 0; i < totalTables; i++)
            {
                var tableManifest = manifest.Tables[i];
                if (progressCallback != null)
                {
                    progressCallback(string.Format("Worker [{0}/{1}]: Designing exhaustive schema for '{2}'...", i + 1, totalTables, tableManifest.DisplayName ?? tableManifest.SchemaName), i + 1, totalTables);
                }

                string workerPrompt = PromptTemplates.GetWorkerTablePrompt(effectivePrefix, tableManifest, userPrompt);
                string workerRaw;

                TablePlan table = null;
                for (int workerAttempt = 1; workerAttempt <= 2; workerAttempt++)
                {
                    bool workerFailed = false;
                    try
                    {
                        if (string.Equals(settings.AiProvider, "Claude", StringComparison.OrdinalIgnoreCase))
                        {
                            workerRaw = await CallClaudeRawAsync(workerPrompt, "You are an expert Dataverse table specialist. Return ONLY a single raw JSON object matching the table specification.", settings);
                        }
                        else
                        {
                            workerRaw = await CallGeminiRawAsync(workerPrompt, settings, 0.2, null, true);
                        }

                        table = SchemaJsonParser.ParseTable(workerRaw);
                        if (table != null && table.Attributes != null && table.Attributes.Count > 1)
                        {
                            break; // Valid rich table obtained
                        }
                    }
                    catch
                    {
                        workerFailed = true;
                    }

                    if (workerFailed && workerAttempt == 1)
                    {
                        await Task.Delay(2000); // Brief pause outside catch
                    }
                }

                if (table != null && table.Attributes != null && table.Attributes.Count > 0)
                {
                    if (string.IsNullOrWhiteSpace(table.SchemaName)) table.SchemaName = tableManifest.SchemaName;
                    if (string.IsNullOrWhiteSpace(table.DisplayName)) table.DisplayName = tableManifest.DisplayName;
                    masterPlan.Tables.Add(table);
                }
                else
                {
                    // Fallback stub table only if both attempts failed
                    var fallbackTable = new TablePlan
                    {
                        SchemaName = tableManifest.SchemaName,
                        DisplayName = tableManifest.DisplayName,
                        Description = tableManifest.Description,
                        PrimaryAttributeName = (tableManifest.IsStandardTable ? "name" : (effectivePrefix + "_name")),
                        PrimaryAttributeDisplayName = "Name"
                    };
                    fallbackTable.Attributes.Add(new AttributePlan
                    {
                        SchemaName = fallbackTable.PrimaryAttributeName,
                        DisplayName = "Name",
                        DataType = "Text",
                        IsRequired = true
                    });
                    masterPlan.Tables.Add(fallbackTable);
                }

                // Proactive rate limiting: 13 requests per minute (well under the 15 RPM limit)
                // If we've made 15 requests, wait 55 seconds so the rolling window resets safely
                if ((i + 1) % 15 == 0 && (i + 1) < totalTables)
                {
                    if (progressCallback != null)
                    {
                        progressCallback(string.Format("Rate Limit Safety: Pausing 55s to stay under Gemini 15 RPM quota (Completed {0}/{1} tables)...", i + 1, totalTables), i + 1, totalTables);
                    }
                    await Task.Delay(55000);
                }
                else
                {
                    // Regular smooth pacing between individual table calls
                    await Task.Delay(1000);
                }
            }

            // Sanitize all table names, attributes, relations, and strip code file names
            SchemaJsonParser.SanitizePlan(masterPlan);

            // =========================================================================
            // Phase 4: Dedicated Script Specialist Agent (One Agent per Script with Multi-Table Context)
            // =========================================================================
            // Smart Filtering: Only generate dedicated scripts for ~12-15 core operational & business tables,
            // skipping pure reference, lookup, and junction tables (e.g. dxc_pays, dxc_secteur, dxc_abpays, BPF tables)
            var scriptableTables = masterPlan.Tables.Where(t => IsScriptableOperationalTable(t, effectivePrefix)).ToList();

            if (scriptableTables.Count > 0)
            {
                masterPlan.Solution.GenerateClientScript = true;
                int totalScripts = scriptableTables.Count;
                for (int sIdx = 0; sIdx < totalScripts; sIdx++)
                {
                    var targetTable = scriptableTables[sIdx];

                    // Gather related tables (parents referenced by lookups and children referencing this table)
                    var relatedTableNames = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    if (targetTable.Relationships != null)
                    {
                        foreach (var r in targetTable.Relationships)
                        {
                            if (!string.IsNullOrWhiteSpace(r.ParentTable)) relatedTableNames.Add(r.ParentTable);
                        }
                    }

                    foreach (var otherTable in masterPlan.Tables)
                    {
                        if (otherTable.Relationships != null && otherTable.Relationships.Any(r => string.Equals(r.ParentTable, targetTable.SchemaName, StringComparison.OrdinalIgnoreCase)))
                        {
                            relatedTableNames.Add(otherTable.SchemaName);
                        }
                    }

                    var relatedTables = masterPlan.Tables.Where(t => 
                        !string.Equals(t.SchemaName, targetTable.SchemaName, StringComparison.OrdinalIgnoreCase) && 
                        relatedTableNames.Contains(t.SchemaName)).Take(4).ToList();

                    if (progressCallback != null)
                    {
                        progressCallback(string.Format("Script Agent [{0}/{1}]: Formulating multi-table JavaScript logic for '{2}'...", 
                            sIdx + 1, totalScripts, targetTable.DisplayName ?? targetTable.SchemaName), sIdx + 1, totalScripts);
                    }

                    string scriptPrompt = PromptTemplates.GetScriptSpecialistPrompt(effectivePrefix, targetTable, relatedTables, userPrompt);
                    string scriptRaw = null;
                    ClientScriptPlan generatedScript = null;

                    for (int scriptAttempt = 1; scriptAttempt <= 3 && generatedScript == null; scriptAttempt++)
                    {
                        bool attemptFailed = false;
                        try
                        {
                            if (string.Equals(settings.AiProvider, "Claude", StringComparison.OrdinalIgnoreCase))
                            {
                                scriptRaw = await CallClaudeRawAsync(scriptPrompt, "You are an expert Dataverse JavaScript client scripting specialist. Return ONLY a single raw JSON object.", settings);
                            }
                            else
                            {
                                scriptRaw = await CallGeminiRawAsync(scriptPrompt, settings, 0.2, null, true);
                            }

                            var scriptPlan = SchemaJsonParser.ParseClientScript(scriptRaw);
                            if (scriptPlan != null && !string.IsNullOrWhiteSpace(scriptPlan.JavaScriptCode))
                            {
                                generatedScript = scriptPlan;
                            }
                            else
                            {
                                attemptFailed = true;
                            }
                        }
                        catch
                        {
                            attemptFailed = true;
                        }

                        if (attemptFailed && scriptAttempt < 3)
                        {
                            await Task.Delay(2000 * scriptAttempt);
                        }
                    }

                    if (generatedScript != null)
                    {
                        generatedScript.ScriptName = BuildScriptName(effectivePrefix, targetTable.SchemaName);
                        if (string.IsNullOrWhiteSpace(generatedScript.TargetTable))
                        {
                            generatedScript.TargetTable = targetTable.SchemaName;
                        }
                        targetTable.ClientScripts.Add(generatedScript);
                    }
                    else
                    {
                        // Fallback script with structured standard onLoad
                        var fbScript = new ClientScriptPlan
                        {
                            ScriptName = BuildScriptName(effectivePrefix, targetTable.SchemaName),
                            DisplayName = string.Format("{0} Client Script", targetTable.DisplayName),
                            TargetTable = targetTable.SchemaName,
                            JavaScriptCode = string.Format(
@"/**
 * Form Script for {0} ({1})
 * Context-aware Client Script
 */
function {1}_onLoad(executionContext) {{
    var formContext = executionContext.getFormContext();
    console.log('{0} form loaded.');
}}
window.{1}_onLoad = {1}_onLoad;
", targetTable.DisplayName, targetTable.SchemaName.ToLowerInvariant())
                        };
                        fbScript.EventHandlers.Add(new ScriptEventHandlerPlan
                        {
                            EventType = "onLoad",
                            FunctionName = string.Format("{0}_onLoad", targetTable.SchemaName.ToLowerInvariant()),
                            Description = "Initializes form",
                            PassExecutionContext = true
                        });
                        targetTable.ClientScripts.Add(fbScript);
                    }

                    // Proactive rate limiting for script calls
                    if ((sIdx + 1) % 13 == 0 && (sIdx + 1) < totalScripts)
                    {
                        if (progressCallback != null)
                        {
                            progressCallback(string.Format("Script Agent Safety: Pausing 55s to stay under Gemini 15 RPM quota (Completed {0}/{1} scripts)...", sIdx + 1, totalScripts), sIdx + 1, totalScripts);
                        }
                        await Task.Delay(55000);
                    }
                    else
                    {
                        await Task.Delay(1000);
                    }
                }
            }

            int totalCols = masterPlan.Tables.Sum(t => t.Attributes.Count);
            int totalGeneratedScripts = masterPlan.Tables.Sum(t => t.ClientScripts != null ? t.ClientScripts.Count : 0);

            if (progressCallback != null)
            {
                progressCallback(string.Format("Lego Assembly Complete: Assembled {0} tables ({1} columns) and {2} dedicated client scripts in memory!", 
                    masterPlan.Tables.Count, totalCols, totalGeneratedScripts), totalTables, totalTables);
            }

            return masterPlan;
        }

        internal static string BuildScriptName(string prefix, string tableSchemaName)
        {
            string p = (prefix ?? "ai").Trim().ToLowerInvariant();
            string s = (tableSchemaName ?? string.Empty).Trim().ToLowerInvariant();
            return s.StartsWith(p + "_", StringComparison.Ordinal)
                ? s + "_scripts.js"
                : p + "_" + s + "_scripts.js";
        }

        private static bool IsScriptableOperationalTable(TablePlan t, string prefix)
        {
            if (t == null || string.IsNullOrWhiteSpace(t.SchemaName)) return false;
            string s = t.SchemaName.ToLowerInvariant().Trim();

            // 1. Skip BPF process tables completely (their logic belongs on the host entity form)
            if (s.Contains("phase") || s.Contains("bpf") || s.Contains("process"))
            {
                return false;
            }

            // 2. Skip platform & utility tables
            if (s == "territory" || s == "systemuser" || s == "businessunit" || s == "organization")
            {
                return false;
            }

            // 3. Skip pure lookup/reference/sub-junction tables that never require UI scripting
            if (s.EndsWith("_pays") || s.EndsWith("_secteur") || s.EndsWith("_abpays") || s.EndsWith("_absecteurs") || 
                s.EndsWith("_paysevsnement") || s.EndsWith("_regionamenageur") || s.EndsWith("_ctpslocalisationprojet") || 
                s.EndsWith("_cnilocalisation") || s.EndsWith("_secteurcompte") || s.EndsWith("_calendrierprvisionnelab") || 
                s.EndsWith("_partenairesab") || s.EndsWith("_entrepriseaccompagnee") || s.EndsWith("_eventinstitutionsrencontrees") || 
                s.EndsWith("_sousevenement") || s.EndsWith("_contactdelorganisateur") || s.EndsWith("_organisateur") ||
                s.Contains("type") || s.Contains("nature") || s.Contains("statut") || s.Contains("source") ||
                s.Contains("filiere") || s.Contains("sousfiliere") || s.Contains("territoire"))
            {
                return false;
            }

            // 4. Core operational tables that need rich client scripts (validations, calculations, notifications, BPF stage locks)
            var coreKeywords = new[]
            {
                "lead", "account", "contact", "appointment",
                "opportunite", "qualification",
                "projetdemarchage", "fichedidentificationprojet", "projet",
                "mou", "avenant",
                "actionbusiness", "evenement", "delegation",
                "aftercare", "doleance", "requete",
                "amenageur", "foncier"
            };

            bool matchesCore = coreKeywords.Any(k => s.Contains(k));
            if (!matchesCore) return false;

            // 5. Must have at least 4 attributes (safety against empty stubs)
            return (t.Attributes != null && t.Attributes.Count >= 4);
        }

        public async Task<string> TestConnectionAsync(PluginSettings settings)
        {
            if (settings == null) throw new ArgumentNullException("settings");
            if (string.Equals(settings.AiProvider, "Claude", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(settings.ClaudeApiKey))
                {
                    throw new ArgumentException("Claude API Key cannot be empty.");
                }

                string response = await CallClaudeRawAsync("Say 'Connection OK' and nothing else.", "You are a test assistant.", settings);
                return response.Trim();
            }
            else
            {
                if (string.IsNullOrWhiteSpace(settings.GeminiApiKey))
                {
                    throw new ArgumentException("Gemini API Key cannot be empty.");
                }

                string response = await CallGeminiRawAsync("Say 'Connection OK' and nothing else.", settings, 0.0, "LOW");
                return response.Trim();
            }
        }

        public async Task<List<string>> FetchAvailableGeminiModelsAsync(string apiKey)
        {
            if (string.IsNullOrWhiteSpace(apiKey))
            {
                throw new ArgumentException("Please enter your Gemini API Key first.");
            }

            string url = string.Format("https://generativelanguage.googleapis.com/v1beta/models?key={0}&pageSize=200", Uri.EscapeDataString(apiKey.Trim()));
            var response = await HttpClient.GetAsync(url);
            string json = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
            {
                throw new InvalidOperationException(string.Format("Failed to fetch models ({0}): {1}", (int)response.StatusCode, json));
            }

            var result = new List<string>();
            var parsed = Newtonsoft.Json.Linq.JObject.Parse(json);
            var models = parsed["models"] as Newtonsoft.Json.Linq.JArray;
            if (models != null)
            {
                foreach (var item in models)
                {
                    string name = (string)item["name"];
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    if (name.StartsWith("models/", StringComparison.OrdinalIgnoreCase))
                        name = name.Substring("models/".Length);

                    var methods = item["supportedGenerationMethods"] as Newtonsoft.Json.Linq.JArray;
                    bool supportsGenerate = methods != null && methods.Any(m => string.Equals((string)m, "generateContent", StringComparison.OrdinalIgnoreCase));
                    if (!supportsGenerate) continue;

                    string lower = name.ToLowerInvariant();
                    if (lower.Contains("embedding") || lower.Contains("-tts") || lower.Contains("image") ||
                        lower.Contains("imagen") || lower.Contains("veo") || lower.Contains("lyria") ||
                        lower.Contains("transcribe") || lower.Contains("live") || lower.Contains("aqa"))
                    {
                        continue;
                    }

                    if (!result.Contains(name, StringComparer.OrdinalIgnoreCase))
                    {
                        result.Add(name);
                    }
                }
            }

            return result
                .OrderByDescending(m => m, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public async Task<List<string>> FetchAvailableClaudeModelsAsync(string apiKey)
        {
            if (string.IsNullOrWhiteSpace(apiKey))
            {
                throw new ArgumentException("Please enter your Claude API Key first.");
            }

            using (var request = new HttpRequestMessage(HttpMethod.Get, "https://api.anthropic.com/v1/models?limit=100"))
            {
                request.Headers.Add("x-api-key", apiKey.Trim());
                request.Headers.Add("anthropic-version", "2023-06-01");

                var response = await HttpClient.SendAsync(request);
                string json = await response.Content.ReadAsStringAsync();

                if (!response.IsSuccessStatusCode)
                {
                    throw new InvalidOperationException(string.Format("Failed to fetch Claude models ({0}): {1}", (int)response.StatusCode, json));
                }

                var result = new List<string>();
                var parsed = Newtonsoft.Json.Linq.JObject.Parse(json);
                var data = parsed["data"] as Newtonsoft.Json.Linq.JArray;
                if (data != null)
                {
                    foreach (var item in data)
                    {
                        string id = (string)item["id"];
                        if (!string.IsNullOrWhiteSpace(id) && !result.Contains(id, StringComparer.OrdinalIgnoreCase))
                        {
                            result.Add(id);
                        }
                    }
                }
                return result;
            }
        }

        #region Gemini Integration

        private async Task<SolutionPlan> GenerateWithGeminiAsync(string userPrompt, PluginSettings settings)
        {
            if (string.IsNullOrWhiteSpace(settings.GeminiApiKey))
            {
                throw new InvalidOperationException("Gemini API Key is not set. Please open Settings and enter your Google AI Studio API key.");
            }

            string systemPrompt = PromptTemplates.GetSystemPrompt(settings.DefaultPublisherPrefix);
            string fullPrompt = systemPrompt + "\n\nUSER REQUIREMENT:\n" + userPrompt;

            string rawResponse = await CallGeminiRawAsync(fullPrompt, settings, 0.2, null, true);
            return SchemaJsonParser.Parse(rawResponse);
        }

        private async Task<string> CallGeminiRawAsync(string prompt, PluginSettings settings, double temperature = 0.2, string thinkingLevel = null, bool expectJson = false)
        {
            string model = string.IsNullOrWhiteSpace(settings.GeminiModel) ? "gemini-3.5-flash-lite" : settings.GeminiModel.Trim();
            string url = string.Format("https://generativelanguage.googleapis.com/v1beta/models/{0}:generateContent?key={1}", model, (settings.GeminiApiKey ?? string.Empty).Trim());

            string effectiveThinking = thinkingLevel ?? settings.GeminiThinkingLevel ?? "HIGH";
            bool useThinking = !string.IsNullOrWhiteSpace(effectiveThinking) && !string.Equals(effectiveThinking, "OFF", StringComparison.OrdinalIgnoreCase);

            var generationConfigDict = new Dictionary<string, object>
            {
                { "temperature", temperature },
                { "maxOutputTokens", 16384 }
            };
            if (expectJson)
            {
                generationConfigDict["responseMimeType"] = "application/json";
            }
            if (useThinking)
            {
                generationConfigDict["thinkingConfig"] = new
                {
                    thinkingLevel = effectiveThinking.ToUpperInvariant()
                };
            }

            var payload = new
            {
                contents = new[]
                {
                    new
                    {
                        role = "user",
                        parts = new[]
                        {
                            new { text = prompt }
                        }
                    }
                },
                generationConfig = generationConfigDict
            };

            string jsonPayload = JsonConvert.SerializeObject(payload);

            int maxAttempts = 3;
            for (int attempt = 1; attempt <= maxAttempts; attempt++)
            {
                using (var content = new StringContent(jsonPayload, Encoding.UTF8, "application/json"))
                {
                    var response = await HttpClient.PostAsync(url, content);
                    string responseText = await response.Content.ReadAsStringAsync();

                    int code = (int)response.StatusCode;
                    bool isTransient = (code == 429 || code == 500 || code == 502 || code == 503 || code == 504);
                    if (isTransient && attempt < maxAttempts)
                    {
                        await Task.Delay(3000 * attempt);
                        continue;
                    }

                    if (!response.IsSuccessStatusCode)
                    {
                        throw new HttpRequestException(string.Format("Gemini API error ({0}): {1}", response.StatusCode, responseText));
                    }

                    JObject result = JObject.Parse(responseText);
                    var parts = result.SelectToken("candidates[0].content.parts") as JArray;
                    if (parts != null && parts.Count > 0)
                    {
                        var sb = new StringBuilder();
                        foreach (var p in parts)
                        {
                            bool isThought = p["thought"] != null && p["thought"].Type == JTokenType.Boolean && p["thought"].Value<bool>();
                            if (isThought) continue;
                            string t = (string)p["text"];
                            if (!string.IsNullOrEmpty(t)) sb.Append(t);
                        }
                        if (sb.Length == 0)
                        {
                            foreach (var p in parts)
                            {
                                string t = (string)p["text"];
                                if (!string.IsNullOrEmpty(t)) sb.Append(t);
                            }
                        }
                        if (sb.Length > 0)
                        {
                            return sb.ToString();
                        }
                    }

                    var textPart = result.SelectToken("candidates[0].content.parts[0].text");
                    if (textPart == null)
                    {
                        throw new InvalidOperationException("Gemini returned an empty response or unexpected structure.");
                    }

                    return textPart.ToString();
                }
            }

            throw new InvalidOperationException("Failed to get response from Gemini after retries.");
        }

        #endregion

        #region Claude Integration

        private async Task<SolutionPlan> GenerateWithClaudeAsync(string userPrompt, PluginSettings settings)
        {
            if (string.IsNullOrWhiteSpace(settings.ClaudeApiKey))
            {
                throw new InvalidOperationException("Claude API Key is not set. Please open Settings and enter your Anthropic API key.");
            }

            string systemPrompt = PromptTemplates.GetSystemPrompt(settings.DefaultPublisherPrefix);
            string rawResponse = await CallClaudeRawAsync(userPrompt, systemPrompt, settings);
            return SchemaJsonParser.Parse(rawResponse);
        }

        private async Task<string> CallClaudeRawAsync(string userPrompt, string systemPrompt, PluginSettings settings, double? temperature = null)
        {
            string model = string.IsNullOrWhiteSpace(settings.ClaudeModel) ? "claude-sonnet-5-5" : settings.ClaudeModel.Trim();
            string url = "https://api.anthropic.com/v1/messages";

            object payload;
            if (temperature.HasValue)
            {
                payload = new
                {
                    model = model,
                    max_tokens = 8192,
                    temperature = temperature.Value,
                    system = systemPrompt,
                    messages = new[]
                    {
                        new
                        {
                            role = "user",
                            content = userPrompt
                        }
                    }
                };
            }
            else
            {
                payload = new
                {
                    model = model,
                    max_tokens = 8192,
                    system = systemPrompt,
                    messages = new[]
                    {
                        new
                        {
                            role = "user",
                            content = userPrompt
                        }
                    }
                };
            }

            string jsonPayload = JsonConvert.SerializeObject(payload);
            int maxAttempts = 3;
            for (int attempt = 1; attempt <= maxAttempts; attempt++)
            {
                using (var request = new HttpRequestMessage(HttpMethod.Post, url))
                {
                    request.Headers.Add("x-api-key", (settings.ClaudeApiKey ?? string.Empty).Trim());
                    request.Headers.Add("anthropic-version", "2023-06-01");
                    request.Content = new StringContent(jsonPayload, Encoding.UTF8, "application/json");

                    var response = await HttpClient.SendAsync(request);
                    string responseText = await response.Content.ReadAsStringAsync();

                    int code = (int)response.StatusCode;
                    bool isTransient = (code == 429 || code == 500 || code == 502 || code == 503 || code == 504 || code == 529);
                    if (isTransient && attempt < maxAttempts)
                    {
                        await Task.Delay(3000 * attempt);
                        continue;
                    }

                    if (!response.IsSuccessStatusCode)
                    {
                        throw new HttpRequestException(string.Format("Claude API error ({0}): {1}", response.StatusCode, responseText));
                    }

                    JObject result = JObject.Parse(responseText);
                    var contentArr = result["content"] as JArray;
                    if (contentArr != null && contentArr.Count > 0)
                    {
                        var sb = new StringBuilder();
                        foreach (var item in contentArr)
                        {
                            if (string.Equals((string)item["type"], "text", StringComparison.OrdinalIgnoreCase))
                            {
                                string t = (string)item["text"];
                                if (!string.IsNullOrEmpty(t)) sb.Append(t);
                            }
                        }
                        if (sb.Length > 0) return sb.ToString();
                    }

                    var contentPart = result.SelectToken("content[0].text");
                    if (contentPart == null)
                    {
                        throw new InvalidOperationException("Claude returned an empty response or unexpected structure.");
                    }

                    return contentPart.ToString();
                }
            }

            throw new InvalidOperationException("Failed to get response from Claude after retries.");
        }

        #endregion

        #region AI Assistant Live Solution Modification

        public async Task<SolutionPlan> ModifySolutionPlanWithAiAsync(
            SolutionPlan currentPlan,
            TablePlan focusedTable,
            string userModificationPrompt,
            PluginSettings settings,
            Action<string> progressCallback = null)
        {
            if (currentPlan == null) throw new ArgumentNullException("currentPlan");
            if (settings == null) throw new ArgumentNullException("settings");
            if (string.IsNullOrWhiteSpace(userModificationPrompt)) throw new ArgumentNullException("userModificationPrompt");

            if (string.Equals(settings.AiProvider, "Claude", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(settings.ClaudeApiKey))
                    throw new InvalidOperationException("Claude API Key is not set. Please open Settings and enter your Anthropic API key.");
            }
            else
            {
                if (string.IsNullOrWhiteSpace(settings.GeminiApiKey))
                    throw new InvalidOperationException("Gemini API Key is not set. Please open Settings and enter your Google AI Studio API key.");
            }

            // Resolve target table from userModificationPrompt if user explicitly named a table
            if (currentPlan != null && currentPlan.Tables != null && !string.IsNullOrWhiteSpace(userModificationPrompt))
            {
                string promptLower = userModificationPrompt.ToLowerInvariant();
                TablePlan bestMatch = null;
                int bestScore = 0;

                foreach (var tbl in currentPlan.Tables)
                {
                    if (tbl == null) continue;
                    string sName = (tbl.SchemaName ?? "").ToLowerInvariant().Trim();
                    string dName = (tbl.DisplayName ?? "").ToLowerInvariant().Trim();
                    string pName = (tbl.PluralName ?? "").ToLowerInvariant().Trim();

                    if (!string.IsNullOrEmpty(sName) && promptLower.Contains(sName))
                    {
                        int score = sName.Length + 50;
                        if (score > bestScore) { bestScore = score; bestMatch = tbl; }
                    }
                    if (!string.IsNullOrEmpty(dName) && promptLower.Contains(dName))
                    {
                        int score = dName.Length + 40;
                        if (score > bestScore) { bestScore = score; bestMatch = tbl; }
                    }
                    if (!string.IsNullOrEmpty(pName) && promptLower.Contains(pName))
                    {
                        int score = pName.Length + 30;
                        if (score > bestScore) { bestScore = score; bestMatch = tbl; }
                    }

                    string cleanSchema = sName.Contains("_") ? sName.Substring(sName.IndexOf('_') + 1) : sName;
                    if (!string.IsNullOrEmpty(cleanSchema) && cleanSchema.Length >= 4 && promptLower.Contains(cleanSchema))
                    {
                        int score = cleanSchema.Length + 20;
                        if (score > bestScore) { bestScore = score; bestMatch = tbl; }
                    }
                }

                if (bestMatch != null)
                {
                    focusedTable = bestMatch;
                }
            }

            if (progressCallback != null)
            {
                string scopeDesc = focusedTable != null ? ("table '" + focusedTable.DisplayName + "'") : "the entire solution";
                progressCallback(string.Format("AI Assistant: Analyzing request and formulating surgical delta for {0}...", scopeDesc));
            }

            // Determine related tables for context if focused on a table
            var relatedTables = new System.Collections.Generic.List<TablePlan>();
            if (focusedTable != null && currentPlan.Tables != null)
            {
                var relNames = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (focusedTable.Relationships != null)
                {
                    foreach (var r in focusedTable.Relationships)
                    {
                        if (!string.IsNullOrWhiteSpace(r.ParentTable)) relNames.Add(r.ParentTable);
                    }
                }
                foreach (var t in currentPlan.Tables)
                {
                    if (t.Relationships != null && t.Relationships.Any(r => string.Equals(r.ParentTable, focusedTable.SchemaName, StringComparison.OrdinalIgnoreCase)))
                    {
                        relNames.Add(t.SchemaName);
                    }
                }

                relatedTables = currentPlan.Tables.Where(t => 
                    !string.Equals(t.SchemaName, focusedTable.SchemaName, StringComparison.OrdinalIgnoreCase) && 
                    relNames.Contains(t.SchemaName)).Take(4).ToList();
            }

            string prefix = (currentPlan.Solution != null && !string.IsNullOrWhiteSpace(currentPlan.Solution.PublisherPrefix))
                ? currentPlan.Solution.PublisherPrefix.Trim()
                : (string.IsNullOrWhiteSpace(settings.DefaultPublisherPrefix) ? "ai" : settings.DefaultPublisherPrefix.Trim());

            string prompt = PromptTemplates.GetSolutionAssistantPrompt(prefix, currentPlan, focusedTable, relatedTables, userModificationPrompt);

            string rawResponse = null;
            if (string.Equals(settings.AiProvider, "Claude", StringComparison.OrdinalIgnoreCase))
            {
                rawResponse = await CallClaudeRawAsync(prompt, "You are an expert Microsoft Dataverse solutions architect. Output ONLY valid JSON conforming to the delta specification.", settings, 0.0);
            }
            else
            {
                rawResponse = await CallGeminiRawAsync(prompt, settings, 0.0, null, true);
            }

            if (progressCallback != null)
            {
                progressCallback("AI Assistant: Applying delta modifications to in-memory schema...");
            }

            return SchemaJsonParser.ApplyAssistantDelta(rawResponse, currentPlan);
        }

        #endregion

        #region MainForm Scope Declarative Modification Planning

        public async Task<MainFormDesiredStateResponse> PlanMainFormModificationAsync(
            TablePlan targetTable,
            SolutionPlan currentPlan,
            string userInstruction,
            PluginSettings settings,
            Action<string> progressCallback = null,
            IEnumerable<string> selectedScopes = null,
            IEnumerable<AssistantChatTurn> conversationHistory = null)
        {
            if (targetTable == null) throw new ArgumentNullException("targetTable");
            if (settings == null) throw new ArgumentNullException("settings");
            if (string.IsNullOrWhiteSpace(userInstruction)) throw new ArgumentException("userInstruction cannot be empty", "userInstruction");

            if (string.Equals(settings.AiProvider, "Claude", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(settings.ClaudeApiKey))
                    throw new InvalidOperationException("Claude API Key is not set. Please open Settings and enter your Anthropic API key.");
            }
            else
            {
                if (string.IsNullOrWhiteSpace(settings.GeminiApiKey))
                    throw new InvalidOperationException("Gemini API Key is not set. Please open Settings and enter your Google AI Studio API key.");
            }

            if (progressCallback != null)
            {
                progressCallback(string.Format("AI Assistant: Preparing layout context for '{0}'...", targetTable.DisplayName));
            }

            // Find related tables for subgrids or lookup context
            var relatedTables = new List<TablePlan>();
            if (currentPlan != null && currentPlan.Tables != null)
            {
                var relNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (targetTable.Relationships != null)
                {
                    foreach (var r in targetTable.Relationships)
                    {
                        if (!string.IsNullOrWhiteSpace(r.ParentTable)) relNames.Add(r.ParentTable);
                    }
                }
                foreach (var other in currentPlan.Tables)
                {
                    if (other.Relationships != null && other.Relationships.Any(r => string.Equals(r.ParentTable, targetTable.SchemaName, StringComparison.OrdinalIgnoreCase)))
                    {
                        relNames.Add(other.SchemaName);
                    }
                }
                relatedTables = currentPlan.Tables.Where(t =>
                    !string.Equals(t.SchemaName, targetTable.SchemaName, StringComparison.OrdinalIgnoreCase) &&
                    relNames.Contains(t.SchemaName)).Take(4).ToList();
            }

            string prefix = (currentPlan != null && currentPlan.Solution != null && !string.IsNullOrWhiteSpace(currentPlan.Solution.PublisherPrefix))
                ? currentPlan.Solution.PublisherPrefix.Trim()
                : (string.IsNullOrWhiteSpace(settings.DefaultPublisherPrefix) ? "ai" : settings.DefaultPublisherPrefix.Trim());

            string prompt = ScopePromptBuilder.BuildMainFormPrompt(targetTable, relatedTables, prefix, userInstruction, selectedScopes, conversationHistory);

            if (progressCallback != null)
            {
                progressCallback(string.Format("AI Assistant: Querying {0} for layout patch...", settings.AiProvider));
            }

            string rawResponse = null;
            if (string.Equals(settings.AiProvider, "Claude", StringComparison.OrdinalIgnoreCase))
            {
                rawResponse = await CallClaudeRawAsync(prompt, "You are an expert Dataverse forms architect. Return ONLY valid JSON conforming to the layout patch specification. Do not include markdown code block wrappers or explanations outside JSON.", settings, 0.0);
            }
            else
            {
                rawResponse = await CallGeminiRawAsync(prompt, settings, 0.0, null, true);
            }

            if (string.IsNullOrWhiteSpace(rawResponse))
            {
                throw new InvalidOperationException("AI service returned an empty response.");
            }

            string cleanJson = SchemaJsonParser.CleanJsonString(rawResponse);
            var desiredResponse = JsonConvert.DeserializeObject<MainFormDesiredStateResponse>(cleanJson);
            if (desiredResponse == null)
            {
                throw new InvalidOperationException("Could not deserialize AI response into MainFormDesiredStateResponse.");
            }

            return desiredResponse;
        }

        #endregion
    }
}
