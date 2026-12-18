using System.Collections.ObjectModel;
using System.Linq.Expressions;

namespace AI.SmartStandards {

  internal static partial class McpResourceExpressionAnalyzer {

    /// <summary>
    /// Counts the references to a parameter within expressions (used to reject further uses of the service parameter).
    /// </summary>
    private sealed class ParameterUsageCounter : ExpressionVisitor {

      private readonly ParameterExpression _Parameter;
      private int _Count;

      private ParameterUsageCounter(ParameterExpression parameter) {
        _Parameter = parameter;
        _Count = 0;
      }

      /// <summary>
      /// Returns the number of references to the parameter within the given expressions.
      /// </summary>
      public static int Count(ReadOnlyCollection<Expression> expressions, ParameterExpression parameter) {

        ParameterUsageCounter counter = new ParameterUsageCounter(parameter);
        foreach (Expression expression in expressions) {
          counter.Visit(expression);
        }

        return counter._Count;
      }

      /// <summary>
      /// Counts the visited parameter node if it is the observed parameter.
      /// </summary>
      protected override Expression VisitParameter(ParameterExpression node) {
        if (node == _Parameter) {
          _Count++;
        }
        return base.VisitParameter(node);
      }

    }

  }

}
