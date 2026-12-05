using System;
using System.Collections.Generic;

namespace TOR_Core.Framework
{
    /// <summary>
    /// The outcome of an operation that can fail in more than one way: either a value, or the
    /// full list of errors. Use it where a caller needs every error at once (for example all
    /// bad arguments in one XML node), not only the first one.
    /// </summary>
    public sealed class Result<T, TError>
    {
        private readonly T _value;

        private Result(T value, IReadOnlyList<TError> errors)
        {
            _value = value;
            Errors = errors;
        }

        public IReadOnlyList<TError> Errors { get; }

        public bool IsSuccess => Errors.Count == 0;

        public T Value => IsSuccess ? _value : throw new InvalidOperationException("Result has errors.");

        public static Result<T, TError> Ok(T value) => new(value, Array.Empty<TError>());

        public static Result<T, TError> Fail(IReadOnlyList<TError> errors) => errors != null && errors.Count > 0
            ? new Result<T, TError>(default, errors)
            : throw new ArgumentException("No errors.", nameof(errors));
    }
}
