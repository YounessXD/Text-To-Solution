using System;

namespace DataverseAI.TextToSolution.AppCode.Models
{
    public class PluginSettings
    {
        public PluginSettings()
        {
            AiProvider = "Gemini";
            GeminiApiKey = string.Empty;
            GeminiModel = "gemini-3.5-flash-lite";
            GeminiThinkingLevel = "HIGH";

            ClaudeApiKey = string.Empty;
            ClaudeModel = "claude-3-5-sonnet-20241022";

            DefaultPublisherPrefix = "ai";
            DefaultPublisherName = "AI Architect";
            DefaultSolutionVersion = "1.0.0.0";
        }

        public string AiProvider { get; set; }

        // Gemini settings
        public string GeminiApiKey { get; set; }
        public string GeminiModel { get; set; }
        public string GeminiThinkingLevel { get; set; }

        // Claude settings
        public string ClaudeApiKey { get; set; }
        public string ClaudeModel { get; set; }

        // Dataverse defaults
        public string DefaultPublisherPrefix { get; set; }
        public string DefaultPublisherName { get; set; }
        public string DefaultSolutionVersion { get; set; }
    }
}