using System.Linq.Expressions;

namespace Bmp.Application.Querying;

/// <summary>
/// A named, composable filter for query services (not a repository, D2). Criteria are expression trees, so they
/// translate to SQL. Tenant filtering is the DbContext's job and never part of a specification (ISO-1).
/// </summary>
public class Specification<T>
{
    private readonly Expression<Func<T, bool>> _criteria;

    public Specification(Expression<Func<T, bool>> criteria) => _criteria = criteria ?? throw new ArgumentNullException(nameof(criteria));

    public static Specification<T> All { get; } = new(_ => true);

    public Expression<Func<T, bool>> Criteria => _criteria;

    public Specification<T> And(Specification<T> other) => Combine(other, Expression.AndAlso);

    public Specification<T> Or(Specification<T> other) => Combine(other, Expression.OrElse);

    public Specification<T> Not()
    {
        var parameter = _criteria.Parameters[0];
        return new Specification<T>(Expression.Lambda<Func<T, bool>>(Expression.Not(_criteria.Body), parameter));
    }

    public IQueryable<T> Apply(IQueryable<T> source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return source.Where(_criteria);
    }

    public static Specification<T> operator &(Specification<T> left, Specification<T> right) => Guard(left).And(right);

    public static Specification<T> operator |(Specification<T> left, Specification<T> right) => Guard(left).Or(right);

    public static Specification<T> operator !(Specification<T> spec) => Guard(spec).Not();

    private static Specification<T> Guard(Specification<T> spec) => spec ?? throw new ArgumentNullException(nameof(spec));

    private Specification<T> Combine(Specification<T> other, Func<Expression, Expression, BinaryExpression> merge)
    {
        ArgumentNullException.ThrowIfNull(other);
        var parameter = _criteria.Parameters[0];
        var right = new ParameterReplacer(other._criteria.Parameters[0], parameter).Visit(other._criteria.Body);
        return new Specification<T>(Expression.Lambda<Func<T, bool>>(merge(_criteria.Body, right), parameter));
    }

    private sealed class ParameterReplacer(ParameterExpression from, Expression to) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : base.VisitParameter(node);
    }
}

public static class SpecificationExtensions
{
    public static IQueryable<T> Where<T>(this IQueryable<T> source, Specification<T> specification)
    {
        ArgumentNullException.ThrowIfNull(specification);
        return specification.Apply(source);
    }
}
