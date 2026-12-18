# Epic: Declarative MCP Resources for UJMW Service Interfaces

> Status: implemented (RES-1 to RES-7). Deviation: the UJMW request side channel `_` is not part of the RFC 6570
> template; it is accepted as optional JSON query parameter and documented in the resource description instead.
> Extends the MCP facade described in [ideas.md](../ideas.md), [architecture.md](../architecture.md) and [requirements.md](../requirements.md).
> Target: SmartStandards.AiSupport.AspNetCore (.NET 10), namespace AI.SmartStandards.

## 1. Goal and binding design decisions

Expose existing domain service operations as MCP Resources or Resource Templates alongside tools. The domain contract must remain entirely MCP-independent. No resource-provider interface, MCP attributes, extra controllers, changes to UJMW contracts or mandatory manual URI mappings. Existing REST/UJMW behavior and tool-only configurations remain unchanged.

A resource registration is a typed C# expression tree that serves simultaneously as method selector, public parameter contract and executable argument adapter. All otherwise eligible operations included through the existing MCP configuration remain tools by default. Explicit resource registration reclassifies the selected operation, unless the original tool is explicitly retained.

Do not restrict the number or complexity of resource parameters beyond what the compiler and serializers can represent. Read-only semantics are the responsibility of the registering application; do not infer them from HTTP verbs or method-name prefixes. Never expose a known mutating operation as a resource.

## 2. Public API (RES-1)

Add exactly two overloads to McpFacadeOptions, alongside IncludeOperation and IncludeOperationsFromApiGroup:

```csharp
public void Resource(LambdaExpression expression);
public void Resource(LambdaExpression expression, string name, bool keepAlsoAsTool = false);
```

Use System.Linq.Expressions.LambdaExpression and C# natural lambda typing (C# 10+; target is .NET 10). Do not require per-arity generic overloads. Explicit parameter types are necessary without a target delegate signature. Expression-tree language restrictions apply (e.g. no async or statement-bodied lambdas; explicitly supply optional method arguments where required by the compiler).

Examples (illustrative domain contract, not new production interfaces):

```csharp
options.Resource((IDocumentService x) => x.GetDocuments());
options.Resource((IDocumentService x, int id) => x.GetDocument(id));
options.Resource((IDocumentService x, int id) => x.GetDocument(id),
  "Document", keepAlsoAsTool: true);
options.Resource(
  (IDocumentService x, string category, int pageNumber) =>
    x.GetDocuments(category, pageNumber - 1, 50, SortOrder.Date),
  "Documents", keepAlsoAsTool: false);
options.Resource(
  (IDocumentService x, string category) =>
    x.GetDocuments(new DocumentFilter { Category = category, Active = true }),
  "ActiveDocuments");
```

Examples are independent registrations unless explicitly combined. First parameter is always the selected service interface, resolved internally; never published as a URI parameter. Parameters from index 1 onward are the complete external signature, including names and types, in declaration order. The wrapper can rename, reorder, omit, duplicate, transform or combine parameters, inject constants, construct DTOs, and call a service with no externally supplied parameters. No attempt to reconstruct mapping by comparing parameter names with the original method signature.

| Registration | Resource name | Original tool |
|---|---|---|
| None | none | unchanged |
| Resource(lambda) | selected CLR method name | removed |
| Resource(lambda, "Document") | Document | removed |
| Resource(lambda, "Document", false) | Document | removed |
| Resource(lambda, "Document", true) | Document | retained unchanged, including original signature and catalog name |

Do not auto-strip Get/Load/Read prefixes. Explicit name is the resource name, not merely a display title. The first overload deliberately cannot retain the tool. Tool and resource namespaces are distinct in MCP; this is a deliberate framework convention, not a protocol restriction. Retaining a tool does not expose a second adapted tool. Use exact parameter spelling keepAlsoAsTool; do not introduce exposeAsTool aliases.

## 3. Catalog and expression analysis (RES-2)

Current McpToolCatalog builds from explicit operations and ApiExplorer groups and uses route-derived tool names; McpDocumentationProvider resolves XML documentation. Integrate with these mechanisms, do not introduce an unrelated DI-only catalog.

- At registration/catalog initialization, validate a non-null lambda with first parameter a supported service interface, unique named external parameters and a usable return type. Unwrap harmless conversion nodes; require a single identifiable instance method call on the first ParameterExpression as receiver. Nested helper calls, conversions and DTO constructions in arguments are allowed, but reject additional calls on the service parameter, indirect/ambiguous service references and unsupported body shapes. Reject open generic methods, ref/out parameters, void/non-generic Task/ValueTask and types that cannot be bound or serialized. No arbitrary service discovery from client input.
- Resolve the exact interface MethodInfo to its existing UJMW controller action/ApiDescription, using available contract metadata, interface maps and full signature (including overloads). Require an unambiguous eligible existing operation in the selected MCP endpoint configuration; fail with actionable configuration error if missing or ambiguous. Never match by bare method name. An explicit resource registration may target an included operation that would otherwise be rejected by tool-schema generation; resource eligibility must be evaluated separately.
- Store an immutable resource descriptor with interface type, exact method/action identity, name, external parameters, URI template, result type, documentation, keepAlsoAsTool and compiled adapter. Preserve stable ordering and thread-safe publication. Resolve configuration as early as the API descriptions are available; existing catalog is lazily built, so do not force premature MVC discovery.
- Apply tool suppression to both explicit and API-group inclusion before tool-schema generation and tool-name collision validation. Suppressed tools cannot be called by guessing their former names. Preserve REST endpoints. For multiple resources targeting one action, retain the original tool if any declaration explicitly requests keepAlsoAsTool=true; otherwise suppress it. Multiple resources must have distinct canonical URI identities. Reject duplicate/ambiguous resource identities with useful diagnostics.
- Existing operation naming, description replacement, rejected-operation reporting and tool schemas remain unchanged except for intended suppression; avoid dangling documentation references to removed tools.

## 4. URI convention and parameter binding (RES-3)

Resource identity derives from the existing endpoint/contract namespace plus the configured resource name, using a stable absolute custom URI. Proposed default: mcp://resources/<stable-service-or-route-namespace>/<resource-name>. Reuse existing route namespace wherever possible; avoid assembly-qualified names and host-dependent URIs. Specify canonical case and escaping; reject invalid names and collisions. URI is an identifier, not a network destination. No HTTP GET to the URI, no outbound requests or arbitrary route execution.

Generate RFC 6570 query expansion in declared lambda parameter order:
- mcp://resources/documents/Documents (no external parameters)
- mcp://resources/documents/Document{?id}
- mcp://resources/documents/Documents{?category,pageNumber}
- mcp://resources/documents/FilteredDocuments{?filter,limit}

All external parameters are required in v1, including nullable parameters (explicit null convention below). Constants/defaults belong inside the adapter. No fixed arbitrary arity limit. Parse query parameters by name independent of order; reject duplicate, unknown and missing parameters, invalid percent escapes, invalid type conversions and nonmatching scheme/path/authority. Decode exactly once using RFC 3986 percent encoding; define plus as literal plus, not a space. Encode UTF-8. Never interpolate unchecked values into routes.

Plain codecs: string, integral/floating/decimal numbers (InvariantCulture, round-trip where applicable), bool, Guid, enums, DateTime, DateTimeOffset, DateOnly, TimeOnly, TimeSpan using documented invariant formats. Complex objects, arrays, collections and dictionaries: compact JSON then percent-encode. Use the existing Newtonsoft.Json configuration/converters as appropriate, with safe deserialization (no untrusted polymorphic type activation). No arbitrary CLR type names from client input. Do not prohibit a type just because it is complex. Explicit null convention: for nullable value types and nullable/oblivious reference types other than string, reserve decoded literal null where unambiguous; for strings use an explicit reversible convention (e.g. reserve ~null and escape literal leading ~ as ~~), preserving empty string, literal null and all other strings. Document this convention and test round trips. Respect nullability where metadata is available.

Example complex argument: filter=%7B%22active%22%3Atrue%7D&limit=10. URI templates do not have a standard tool-style inputSchema; provide concise parameter types, JSON examples or schema in descriptions for complex values, reusing schema/documentation facilities where practical. Do not invent protocol-required metadata. Apply configurable or existing request/URI size and JSON depth limits for security; no arbitrary complexity restriction. Never log URI query values or DTO payloads.

## 5. Execution and security (RES-4)

Important repository-specific constraint: McpToolInvoker currently constructs an MVC ActionContext, enforces target authorization and invokes IActionInvokerFactory, rather than directly resolving and invoking the service. McpAuthenticationGate currently considers tools only. A naive expression.Compile().DynamicInvoke(service, args) would bypass target action authorization, UJMW filters and side-channel handling.

Preserve the existing MVC/UJMW execution path. Recommended implementation: compile the expression adapter once, replacing the identified service-call node with a typed argument-capture projection (object array or equivalent), keeping normal C# evaluation of its argument expressions. Bind URI values to the external lambda parameters, execute the projection and pass the resulting original-method arguments through the existing target action invocation machinery. The first lambda parameter is a framework-owned service receiver, never deserialized; capture-based execution does not need to resolve the actual service separately because the generated controller resolves it. The original service is invoked exactly once by the controller. If an alternative compiled proxy or direct invocation strategy is used, prove equivalent authorization, filters, side-channel, scope, result and exception semantics before using it. Do not silently skip a pipeline step. Wrapper expressions may not use the service receiver elsewhere; validate this at registration. Do not evaluate user wrappers at registration.

- Extend the authentication gate to use the union of published tool and resource target ActionDescriptors, including resource-only endpoints. Keep custom authenticators, existing localhost behavior, OAuth challenges, logical scope resolution and per-target authorization. A removed tool must not remove its resource's authentication requirements.
- Reuse the target action invoker or extract a common operation invocation core without changing existing tool results. Preserve original UJMW envelope, target principal, headers, DI lifetime, request cancellation, action filters and error behavior. Use correct action arguments and original route/body mapping; do not assume REST GET.
- Preserve the existing transparent UJMW '_' side channel (flat string-to-string dictionary, dot notation, no filtering). Define a reserved optional URI query parameter '_' for resource calls if the underlying operation supports it, JSON-encoded dictionary, documented in URI template; reject a conflicting lambda parameter. It is framework transport metadata, not a service argument. Forward only through the existing side-channel mechanism and keep authorization server-side. Do not put credentials in the URI. Investigate existing response side-channel representation and preserve it via a compatible protocol extension only when supported; never silently drop it.
- Reuse safe diagnostics and project log range 75300–75339. Do not log raw client URIs, query strings, tokens, cookies, IDs, payloads or exception messages in diagnostic traces. Sanitize errors. No cross-user resource caching. Reject unauthorized reads even when the caller knows a valid URI. Keep existing authentication HTTP status/challenge behavior.

## 6. Resource output mapping (RES-5)

Use declared and effective return type and target content metadata to produce MCP ResourceContents. The existing UJMW response envelope is transport metadata; extract the actual return value using the existing conventions, not a guessed property name. Preserve response side-channel handling as above.

| Value | MIME type (default) | MCP field |
|---|---|---|
| string | text/plain | text |
| serializable object, scalar, collection | application/json | text (compact JSON) |
| byte[] | application/octet-stream | blob (standard Base64) |
| Stream | application/octet-stream | blob (standard Base64, bounded read, dispose according to ownership) |
| Task<T>/ValueTask<T> | inferred from T | await once, then map |
| null | application/json | text containing null |

Respect reliable explicit target media type when available (e.g. text/markdown, application/pdf); never claim a MIME type based solely on a name. Handle MVC file/content results where the selected action genuinely supports them. Do not double-serialize a string or JSON payload, expose raw UJMW envelopes as business data or double-Base64 binary data. If transport cannot support a particular result, fail explicitly and document it rather than fake support. No new public MIME-type overload in this epic; richer customization is deferred.

Return result.contents array with the requested concrete uri, mimeType and exactly one of text or blob in each item. Resource errors use JSON-RPC error responses rather than tool isError or structuredContent. Preserve authentication challenges and avoid leaking internal exception data.

## 7. MCP protocol and browser discovery (RES-6)

Extend McpProtocolHandler on the existing POST JSON-RPC endpoint (currently default protocol 2025-11-25):
- initialize: advertise resources capability when resources are configured; listChanged=false, subscribe=false or omitted as appropriate. Do not change tool capability behavior.
- resources/list: fixed-address resources only (no external parameters; a reserved optional side-channel does not turn a fixed business address into an unlisted resource).
- resources/templates/list: variable-address resources with uriTemplate, name, description and inferable mimeType; static discovery entries use uri instead.
- resources/read: validate params.uri, resolve and bind, authorize, invoke and serialize. Unknown URI: standard resource-not-found error (-32002 for the current spec); invalid params -32602; unexpected failure -32603; preserve request ID. Honor negotiated protocol and existing notification behavior. Support the standard list response shape and cursor handling if needed; a complete bounded catalog may be returned in one page.
- Extend McpIndexPageRenderer to show Resources and Resource Templates separately from Tools, including name, URI/template, descriptions and parameter hints; escape all HTML. Preserve browser login and SSE behavior. Update documentation provider and diagnostic dispatch allow-list to include fixed resource operation names.
- No protocol-version upgrade merely to introduce resources. Verify behavior against https://modelcontextprotocol.io/specification/2025-11-25/server/resources and https://www.rfc-editor.org/rfc/rfc6570 before implementation. No subscriptions, notifications, completion, resource links from tools, generic Tool(lambda) API or client/harness resource consumption in this epic.

## 8. Implementation work packages

- [x] RES-1: Public overloads, registrations and examples.
- [x] RES-2: Exact interface-action resolution, expression validation, compiled argument adapter, immutable catalog, suppression rules.
- [x] RES-3: URI construction/matching, invariant and JSON codecs, metadata and limits.
- [x] RES-4: Shared secure MVC invocation, authentication union, side channel and cancellation.
- [x] RES-5: Typed text/binary result conversion and sanitized errors.
- [x] RES-6: Protocol dispatch, capability and browser index.
- [x] RES-7: Regression/integration tests, sample registration, documentation and requirement updates.

Relevant files: McpFacadeOptions.cs, McpToolCatalog.cs, McpToolInvoker.cs, McpProtocolHandler.cs, McpAuthenticationGate.cs, McpDocumentationProvider.cs, McpIndexPageRenderer.cs, McpDiagnosticTrace.cs, McpEndpointRouteBuilderExtensions.cs; inspect existing DI registration and UJMW metadata. Add new .cs files to matching shared .projitems (verify both repository variants as applicable). Follow repository coding style and .agents/skills/most-important-details-for-smartstandards-aisupport/SKILL.md. Do not change generated changelog.md/versioninfo.json or unrelated shared contracts/packages. Update requirements.md, architecture.md and quickstart.md on implementation; keep the epic as design trace.

## 9. Acceptance tests / definition of done (RES-7)

Extend existing McpFacadeTest.cs and add focused tests as needed, with in-process ASP.NET/UJMW integration coverage (no external credentials).

- Both overloads compile with zero, one and several external parameters; complex DTO parameters work; explicit types and keepAlsoAsTool named argument demonstrated.
- Method selection by exact interface/action identity including overloaded and route-renamed methods; ambiguous mapping fails. No service call during discovery or registration.
- Resource(lambda) removes the original tool from list AND call dispatch; rename false removes it, true retains unchanged original signature; multiple mappings and explicit/group registration interaction follow section 3.
- Adapter supports fixed page size/sort order, reordered/renamed args, computed page index, DTO construction, no external arguments. Client cannot override hidden constants; service invoked exactly once.
- Static discovery and templated discovery are distinct and correctly shaped; initialize and read comply with supported MCP revision. Existing tool-only behavior, REST routes and browser login unchanged.
- URI round trips: Unicode, percent, plus, ampersand, equals, empty strings, nulls, literal reserved markers, culture-sensitive numbers, dates, GUIDs, enums, nested DTO, array and dictionary. Reject malformed, missing, duplicate, extra or oversized input without executing target.
- Return string without double encoding, object/collection as JSON text, bytes/stream as Base64, async where supported, null and target MIME types; correct concrete URI and no UJMW envelope leakage.
- Resource-only secured endpoint still requires authentication; anonymous, denied, authorized and OAuth challenge paths; custom gate and target filters retained. Verify cross-tenant restrictions, transparent side-channel passthrough including unknown keys and no sensitive diagnostics.
- Unknown resource, invalid params, backend exception and cancellation produce correct safe errors. No outbound URI resolution or unexpected mutation.
- Concurrent reads use independent request scopes; catalog deterministic and immutable; no cross-user cached data.
- Browser index renders resource information safely. New source files included in .projitems; build and tests pass on implementation machine; existing regression suite passes. Document any target-framework or UJMW transport limitation rather than weakening security.

## 10. Explicit boundaries and implementation decisions

The API and lambda semantics are binding. The proposed URI namespace, invariant codecs, null encoding, multi-registration retention rule, and secure MVC argument projection are implementation defaults selected to make the epic executable without additional design meetings. Verify against actual UJMW metadata and existing serializer conventions; adjust internal details only if necessary, preserving public behavior and documenting deviations. The framework must not arbitrarily limit complex resource signatures, but cannot promise serialization of arbitrary nonserializable CLR values. The user of the facade owns read-only semantics and the usability of complex URI contracts. No production implementation or build is requested in the documentation commit.
