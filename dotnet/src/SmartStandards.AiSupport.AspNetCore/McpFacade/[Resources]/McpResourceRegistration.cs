using System;
using System.Linq.Expressions;
using System.Reflection;

namespace AI.SmartStandards {

  /// <summary>
  /// Immutable, already validated result of a 'McpFacadeOptions.Resource(...)' registration: the selected contract
  /// method, the external (URI) parameters and the compiled argument adapter. The mapping to an API action happens
  /// later within the catalog (when the API descriptions are available).
  /// </summary>
  internal sealed class McpResourceRegistration {

    private readonly LambdaExpression _Expression;
    private readonly string _Name;
    private readonly bool _KeepAlsoAsTool;
    private readonly Type _ServiceType;
    private readonly MethodInfo _ContractMethod;
    private readonly ParameterExpression[] _ExternalParameters;
    private readonly Type _ResultType;
    private readonly Func<object[], object[]> _Adapter;

    public McpResourceRegistration(
      LambdaExpression expression,
      string name,
      bool keepAlsoAsTool,
      Type serviceType,
      MethodInfo contractMethod,
      ParameterExpression[] externalParameters,
      Type resultType,
      Func<object[], object[]> adapter
    ) {
      _Expression = expression;
      _Name = name;
      _KeepAlsoAsTool = keepAlsoAsTool;
      _ServiceType = serviceType;
      _ContractMethod = contractMethod;
      _ExternalParameters = externalParameters;
      _ResultType = resultType;
      _Adapter = adapter;
    }

    /// <summary>
    /// The registered lambda (kept as design trace for diagnostics).
    /// </summary>
    public LambdaExpression Expression {
      get {
        return _Expression;
      }
    }

    /// <summary>
    /// The resource name (explicit name or CLR method name).
    /// </summary>
    public string Name {
      get {
        return _Name;
      }
    }

    public bool KeepAlsoAsTool {
      get {
        return _KeepAlsoAsTool;
      }
    }

    /// <summary>
    /// The service interface (type of the first lambda parameter).
    /// </summary>
    public Type ServiceType {
      get {
        return _ServiceType;
      }
    }

    /// <summary>
    /// The exact interface method called by the lambda.
    /// </summary>
    public MethodInfo ContractMethod {
      get {
        return _ContractMethod;
      }
    }

    /// <summary>
    /// The lambda parameters from index 1 onward (= URI parameters in declaration order).
    /// </summary>
    public ParameterExpression[] ExternalParameters {
      get {
        return _ExternalParameters;
      }
    }

    /// <summary>
    /// The effective result type (Task&lt;T&gt; / ValueTask&lt;T&gt; unwrapped to T).
    /// </summary>
    public Type ResultType {
      get {
        return _ResultType;
      }
    }

    /// <summary>
    /// Evaluates the argument expressions of the service call for the given external parameter values and returns
    /// the arguments of the contract method (in contract parameter order). The service itself is never called.
    /// </summary>
    public Func<object[], object[]> Adapter {
      get {
        return _Adapter;
      }
    }

  }

}
