using System;
using System.Collections.Generic;
using System.IO;
using System.Linq.Expressions;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace AI.SmartStandards {

  /// <summary>
  /// Validates the shape of a resource lambda ('(IService x, int id) =&gt; x.GetItem(id)') and compiles the argument
  /// adapter. The lambda is never evaluated here (no service call during registration).
  /// </summary>
  internal static partial class McpResourceExpressionAnalyzer {

    /// <summary>
    /// Name of the reserved URI query parameter which carries the UJMW request side channel.
    /// </summary>
    internal const string SideChannelParameterName = "_";

    private static readonly Regex _ParameterNamePattern = new Regex("^[A-Za-z_][A-Za-z0-9_]{0,63}$", RegexOptions.Compiled);
    private static readonly Regex _ResourceNamePattern = new Regex("^[A-Za-z0-9][A-Za-z0-9_.-]{0,63}$", RegexOptions.Compiled);

    /// <summary>
    /// Analyzes the lambda and returns the validated registration (throws ArgumentException on invalid shapes).
    /// </summary>
    /// <param name="expression">The resource lambda.</param>
    /// <param name="explicitName">The explicit resource name or null (= CLR method name).</param>
    /// <param name="keepAlsoAsTool">True to retain the original tool.</param>
    public static McpResourceRegistration Analyze(LambdaExpression expression, string explicitName, bool keepAlsoAsTool) {

      if (expression == null) {
        throw new ArgumentNullException(nameof(expression));
      }
      if (expression.Parameters.Count == 0) {
        throw new ArgumentException("The MCP resource lambda must declare the service interface as first parameter, e.g. '(IDocumentService x, int id) => x.GetDocument(id)'.", nameof(expression));
      }

      ParameterExpression serviceParameter = expression.Parameters[0];
      Type serviceType = serviceParameter.Type;
      if (!serviceType.IsInterface || serviceType.ContainsGenericParameters) {
        throw new ArgumentException("The first parameter of the MCP resource lambda must be a (closed) service interface, but is '" + serviceType.FullName + "'.", nameof(expression));
      }

      MethodCallExpression call = UnwrapCall(expression.Body, serviceParameter);
      if (call == null) {
        throw new ArgumentException(
          "The body of the MCP resource lambda must be a single method call on the service parameter '" + serviceParameter.Name + "' (e.g. '" + serviceParameter.Name + ".GetDocument(id)').",
          nameof(expression)
        );
      }

      MethodInfo method = call.Method;
      string methodLabel = serviceType.Name + "." + method.Name;
      ValidateMethod(method, methodLabel);

      int serviceReferences = ParameterUsageCounter.Count(call.Arguments, serviceParameter);
      if (serviceReferences > 0) {
        throw new ArgumentException("The arguments of the MCP resource lambda for '" + methodLabel + "' must not use the service parameter '" + serviceParameter.Name + "' again.", nameof(expression));
      }

      ParameterExpression[] externalParameters = new ParameterExpression[expression.Parameters.Count - 1];
      HashSet<string> parameterNames = new HashSet<string>(StringComparer.Ordinal);
      for (int i = 1; i < expression.Parameters.Count; i++) {
        ParameterExpression parameter = expression.Parameters[i];
        ValidateExternalParameter(parameter, methodLabel);
        if (!parameterNames.Add(parameter.Name)) {
          throw new ArgumentException("The MCP resource lambda for '" + methodLabel + "' declares the parameter '" + parameter.Name + "' more than once.", nameof(expression));
        }
        externalParameters[i - 1] = parameter;
      }

      string name = explicitName;
      if (string.IsNullOrWhiteSpace(name)) {
        name = method.Name;
      }
      name = name.Trim();
      if (!_ResourceNamePattern.IsMatch(name)) {
        throw new ArgumentException("The MCP resource name '" + name + "' does not match ^[A-Za-z0-9][A-Za-z0-9_.-]{0,63}$.", nameof(explicitName));
      }

      Type resultType = UnwrapResultType(method.ReturnType);
      Func<object[], object[]> adapter = CompileAdapter(expression, call);

      return new McpResourceRegistration(expression, name, keepAlsoAsTool, serviceType, method, externalParameters, resultType, adapter);
    }

    /// <summary>
    /// Returns the service call of the lambda body (harmless conversion nodes are unwrapped) or null, if the body
    /// is not a single instance call on the service parameter.
    /// </summary>
    private static MethodCallExpression UnwrapCall(Expression body, ParameterExpression serviceParameter) {

      Expression current = UnwrapConversions(body);
      MethodCallExpression call = current as MethodCallExpression;
      if (call == null || call.Object == null) {
        return null;
      }

      Expression receiver = UnwrapConversions(call.Object);
      if (receiver != serviceParameter) {
        return null;
      }

      return call;
    }

    private static Expression UnwrapConversions(Expression expression) {
      Expression current = expression;
      while (current.NodeType == ExpressionType.Convert || current.NodeType == ExpressionType.ConvertChecked) {
        current = ((UnaryExpression)current).Operand;
      }
      return current;
    }

    /// <summary>
    /// Rejects contract methods which cannot be represented as resource (no result, open generics, ref/out,
    /// non-transportable parameters).
    /// </summary>
    private static void ValidateMethod(MethodInfo method, string methodLabel) {

      if (method.IsStatic) {
        throw new ArgumentException("The MCP resource method '" + methodLabel + "' must be an instance method of the service interface.");
      }
      if (method.ContainsGenericParameters) {
        throw new ArgumentException("The MCP resource method '" + methodLabel + "' must not be an open generic method.");
      }

      Type returnType = method.ReturnType;
      if (returnType == typeof(void) || returnType == typeof(Task) || returnType == typeof(ValueTask)) {
        throw new ArgumentException("The MCP resource method '" + methodLabel + "' must return a value (void, Task and ValueTask are not supported).");
      }

      foreach (ParameterInfo parameter in method.GetParameters()) {
        if (parameter.IsOut || parameter.ParameterType.IsByRef) {
          throw new ArgumentException("The MCP resource method '" + methodLabel + "' must not have ref/out parameters ('" + parameter.Name + "').");
        }
        if (parameter.ParameterType == typeof(CancellationToken) || typeof(Delegate).IsAssignableFrom(parameter.ParameterType)) {
          throw new ArgumentException(
            "The MCP resource method '" + methodLabel + "' must not have CancellationToken or callback parameters ('" + parameter.Name + "'), because long-running operations and callbacks cannot be read as resource."
          );
        }
      }
    }

    /// <summary>
    /// Validates an external (URI) parameter: name usable as RFC 6570 variable, not reserved, bindable type.
    /// </summary>
    private static void ValidateExternalParameter(ParameterExpression parameter, string methodLabel) {

      if (string.IsNullOrEmpty(parameter.Name) || !_ParameterNamePattern.IsMatch(parameter.Name)) {
        throw new ArgumentException("The parameter name '" + parameter.Name + "' of the MCP resource lambda for '" + methodLabel + "' must match ^[A-Za-z_][A-Za-z0-9_]{0,63}$.");
      }
      if (string.Equals(parameter.Name, SideChannelParameterName, StringComparison.Ordinal)) {
        throw new ArgumentException("The parameter name '_' of the MCP resource lambda for '" + methodLabel + "' is reserved for the UJMW side channel.");
      }

      Type type = parameter.Type;
      if (parameter.IsByRef || type.IsPointer || type.ContainsGenericParameters) {
        throw new ArgumentException("The parameter '" + parameter.Name + "' of the MCP resource lambda for '" + methodLabel + "' has an unsupported type.");
      }
      if (typeof(Delegate).IsAssignableFrom(type) || typeof(Stream).IsAssignableFrom(type) || type == typeof(CancellationToken) || typeof(Type).IsAssignableFrom(type) || typeof(Expression).IsAssignableFrom(type)) {
        throw new ArgumentException("The parameter '" + parameter.Name + "' of the MCP resource lambda for '" + methodLabel + "' has a type which cannot be bound from a URI ('" + type.Name + "').");
      }
      if ((type.IsInterface || type.IsAbstract) && !McpResourceUriCodec.IsJsonContainerInterface(type)) {
        throw new ArgumentException(
          "The parameter '" + parameter.Name + "' of the MCP resource lambda for '" + methodLabel + "' must have a concrete type (interfaces/abstract classes cannot be bound safely from a URI)."
        );
      }
    }

    /// <summary>
    /// Unwraps Task&lt;T&gt; / ValueTask&lt;T&gt; to T.
    /// </summary>
    internal static Type UnwrapResultType(Type returnType) {
      if (returnType.IsGenericType) {
        Type definition = returnType.GetGenericTypeDefinition();
        if (definition == typeof(Task<>) || definition == typeof(ValueTask<>)) {
          return returnType.GetGenericArguments()[0];
        }
      }
      return returnType;
    }

    /// <summary>
    /// Compiles the argument adapter: the service call node is replaced by an argument capture ('new object[] { args }'),
    /// so that the argument expressions are evaluated with normal C# semantics, but the service is never called.
    /// The service parameter is bound to null (it is not referenced by the arguments, see validation).
    /// </summary>
    private static Func<object[], object[]> CompileAdapter(LambdaExpression expression, MethodCallExpression call) {

      List<Expression> capturedArguments = new List<Expression>();
      foreach (Expression argument in call.Arguments) {
        capturedArguments.Add(System.Linq.Expressions.Expression.Convert(argument, typeof(object)));
      }

      NewArrayExpression capture = System.Linq.Expressions.Expression.NewArrayInit(typeof(object), capturedArguments);
      LambdaExpression captureLambda = System.Linq.Expressions.Expression.Lambda(capture, expression.Parameters);

      ParameterExpression valuesParameter = System.Linq.Expressions.Expression.Parameter(typeof(object[]), "values");
      List<Expression> invokeArguments = new List<Expression>();
      invokeArguments.Add(System.Linq.Expressions.Expression.Constant(null, expression.Parameters[0].Type));
      for (int i = 1; i < expression.Parameters.Count; i++) {
        Expression value = System.Linq.Expressions.Expression.ArrayIndex(valuesParameter, System.Linq.Expressions.Expression.Constant(i - 1));
        invokeArguments.Add(System.Linq.Expressions.Expression.Convert(value, expression.Parameters[i].Type));
      }

      Expression<Func<object[], object[]>> adapter = System.Linq.Expressions.Expression.Lambda<Func<object[], object[]>>(
        System.Linq.Expressions.Expression.Invoke(captureLambda, invokeArguments), valuesParameter
      );

      return adapter.Compile();
    }

  }

}
