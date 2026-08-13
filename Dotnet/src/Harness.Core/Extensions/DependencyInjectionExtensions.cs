using Harness.Abstractions;
using Harness.Abstractions.Modules;
using Harness.Core.Rules;
using Harness.Core.Modules;
using Harness.Core.NeuroCore;
using Harness.Core.Utility;
using Harness.Shared;
using JetBrains.Annotations;
using Microsoft.Extensions.DependencyInjection;

namespace Harness.Core.Extensions;

[UsedImplicitly(ImplicitUseKindFlags.Access, ImplicitUseTargetFlags.Members)]
public static class DependencyInjectionExtensions
{
    extension(IServiceCollection services)
    {
        public IServiceCollection AddHarnessCore()
        {
            services.AddSingleton<IClock, StepClock>();
            services.AddSingleton<IEmbeddingService, EmbeddingService>();
            services.AddSingleton<RulesLoader>();
            services.AddSingleton<DeclarativeMemoryService>();
            services.AddSingleton<LlmClient>();
            services.AddSingleton<SymbolicMatcher>();
            services.AddSingleton<FuzzyConditionEvaluator>();
            services.AddSingleton<ConditionEvaluator>();
            services.AddSingleton<ActionResolver>();
            services.AddSingleton<IProductionUtilityEvaluator, BayesianProductionUtilityEvaluator>();

            services.AddSingleton<DeclarativeMemoryModule>();
            services.AddSingleton<IntentionModule>();

            services.AddSingleton<IModule, DeclarativeMemoryModule>();
            services.AddSingleton<IModule, IntentionModule>();

            services.AddSingleton<INeuroCore, NeuroCore.NeuroCore>();
            services.AddSingleton<IUtilitySelector, UtilitySelector>();
            services.AddSingleton<HarnessCore>();

            return services;
        }
    }
}