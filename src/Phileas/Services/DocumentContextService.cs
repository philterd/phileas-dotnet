/*
 * Copyright 2026 Philterd, LLC
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 *     http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 */

using Phileas.Filters;
using Phileas.Model;

namespace Phileas.Services;

/// <summary>
///     The context service for one document: the caller's <see cref="IContextService" />, which <c>CONTEXT</c>-scoped
///     replacements use, and a map kept only here, which <c>DOCUMENT</c>-scoped replacements use. The map is never
///     written to the caller's service, so two documents filtered in the same context get independent replacements.
///     <para>
///         Each call to a filter service is one document unless it is given one of these. Pass the same one to every
///         call that filters a part of one document, such as the paragraphs of a Word document.
///     </para>
/// </summary>
public sealed class DocumentContextService : IContextService
{
    private readonly object _lock = new();
    private readonly Dictionary<(string Rule, FilterType FilterType, string Token), string> _replacements = new();
    private IContextService? _contextService;
    private int? _dateShiftDays;

    private DocumentContextService(IContextService? contextService)
    {
        _contextService = contextService;
    }

    /// <summary>Creates the context service for a document.</summary>
    /// <param name="contextService">
    ///     The context service for <c>CONTEXT</c>-scoped replacements, or <see langword="null" /> to use the filter
    ///     service's own. One already made for a document is returned as it is.
    /// </param>
    public static DocumentContextService ForDocument(IContextService? contextService = null)
    {
        return contextService as DocumentContextService ?? new DocumentContextService(contextService);
    }

    /// <summary>
    ///     The document a filter call is for: the caller's, or a new one. <paramref name="defaultContextService" />, or
    ///     else a new in-memory store, is used when the caller gave no context service.
    /// </summary>
    internal static DocumentContextService ForCall(IContextService? contextService,
        IContextService? defaultContextService)
    {
        var document = ForDocument(contextService ?? defaultContextService);
        lock (document._lock)
            document._contextService ??= defaultContextService ?? new InMemoryContextService();
        return document;
    }

    /// <inheritdoc />
    public string? Get(string contextName, string token) => _contextService?.Get(contextName, token);

    /// <inheritdoc />
    public void Put(string contextName, string token, string replacement) =>
        _contextService?.Put(contextName, token, replacement);

    /// <inheritdoc />
    public string ComputeValueIfAbsent(string contextName, string key, FilterType filterType,
        Func<string> valueFactory) =>
        _contextService?.ComputeValueIfAbsent(contextName, key, filterType, valueFactory) ?? valueFactory();

    /// <summary>
    ///     The document's replacement for a token, made the first time a strategy with the same settings finds the
    ///     token as that filter type. Nothing is stored when <paramref name="replacementFactory" /> returns
    ///     <see langword="null" />. Two strategies with different settings never share a replacement, so a stricter one
    ///     does not get a weaker one's.
    /// </summary>
    internal string? GetOrAddReplacement(AbstractFilterStrategy strategy, FilterType filterType, string token,
        Func<string?> replacementFactory)
    {
        var key = (strategy.RuleSettings, filterType, token);
        lock (_lock)
        {
            if (_replacements.TryGetValue(key, out var existing))
                return existing;

            var replacement = replacementFactory();
            if (replacement != null)
                _replacements[key] = replacement;
            return replacement;
        }
    }

    /// <summary>The days a random shift moves every date in the document, drawn for the first one.</summary>
    internal int GetOrDrawDateShiftDays(Func<int> draw)
    {
        lock (_lock)
            return _dateShiftDays ??= draw();
    }
}
