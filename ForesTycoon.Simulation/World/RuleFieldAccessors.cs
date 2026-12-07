using System;
using System.Collections.Concurrent;
using System.Linq.Expressions;
using System.Reflection;

namespace ForesTycoon;

/// <summary>One stateless property accessor per runtime field, shared by rule evaluation, editing and checkpoints.</summary>
internal static class RuleFieldAccessors
{
    private static readonly ConcurrentDictionary<PropertyInfo, Func<object, double>> getters = new();
    private static readonly ConcurrentDictionary<PropertyInfo, Action<object, double>> setters = new();
    private static readonly ConcurrentDictionary<PropertyInfo, Func<object, object>> relations = new();

    internal static Func<object, double> Getter(PropertyInfo property) => getters.GetOrAdd(property, BuildGetter);
    internal static Action<object, double> Setter(PropertyInfo property) => setters.GetOrAdd(property, BuildSetter);
    internal static Func<object, object> ObjectGetter(PropertyInfo property) => relations.GetOrAdd(property, BuildRelation);

    private static Func<object, double> BuildGetter(PropertyInfo p)
    {
        var o = Expression.Parameter(typeof(object));
        System.Linq.Expressions.Expression value = Expression.Property(Expression.Convert(o, p.DeclaringType), p);
        if (p.PropertyType == typeof(bool)) value = Expression.Condition(value, Expression.Constant(1d), Expression.Constant(0d));
        else if (p.PropertyType.IsEnum) value = Expression.Convert(value, Enum.GetUnderlyingType(p.PropertyType));
        return Expression.Lambda<Func<object, double>>(Expression.Convert(value, typeof(double)), o).Compile();
    }

    private static Func<object, object> BuildRelation(PropertyInfo property)
    {
        var source = Expression.Parameter(typeof(object));
        return Expression.Lambda<Func<object, object>>(Expression.Convert(
            Expression.Property(Expression.Convert(source, property.DeclaringType), property), typeof(object)), source).Compile();
    }

    private static Action<object, double> BuildSetter(PropertyInfo p)
    {
        var o = Expression.Parameter(typeof(object)); var v = Expression.Parameter(typeof(double));
        System.Linq.Expressions.Expression value;
        if (p.PropertyType == typeof(bool)) value = Expression.NotEqual(v, Expression.Constant(0d));
        else if (p.PropertyType.IsEnum) value = Expression.Convert(Expression.Convert(
            Expression.Call(typeof(Math).GetMethod(nameof(Math.Round), new[] { typeof(double) }), v), Enum.GetUnderlyingType(p.PropertyType)), p.PropertyType);
        else value = Expression.Convert(v, p.PropertyType);
        var body = Expression.Assign(Expression.Property(Expression.Convert(o, p.DeclaringType), p), value);
        return Expression.Lambda<Action<object, double>>(body, o, v).Compile();
    }
}
