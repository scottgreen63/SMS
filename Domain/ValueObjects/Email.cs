//-----------------------------------------------------------------------
// <copyright file="Email.cs" company="SMS Safety Management System">
//     Author: SMS Development Team
//     Copyright (c) 2024 SMS Safety Management System. All rights reserved.
//     Description: Value object representing email with validation rules and business constraints.
// </copyright>
//-----------------------------------------------------------------------

using System.ComponentModel.DataAnnotations;

namespace SMS_Domain.ValueObjects;

public sealed class Email : BaseValueObject
{
    public const int MaxLength = 254;
    private static readonly EmailAddressAttribute EmailAddressValidator = new();

    private Email(string value)
    {
        Value = value;
    }

    public string Value { get; }

    public static Result<Email> Create(string? email)
    {
        var normalizedEmail = email?.Trim() ?? string.Empty;

        return Result.Create(normalizedEmail, DomainErrors.MitigationError.AssignedToRequired)
            .Ensure(value => !string.IsNullOrWhiteSpace(value), DomainErrors.MitigationError.AssignedToRequired)
            .Ensure(value => value.Length <= MaxLength, DomainErrors.MitigationError.AssignedToInvalidEmail)
            .Ensure(value => EmailAddressValidator.IsValid(value), DomainErrors.MitigationError.AssignedToInvalidEmail)
            .Map(value => new Email(value));
    }

    public static bool IsValid(string? email)
    {
        return Create(email).IsSuccess;
    }

    public static bool IsValidOptional(string? email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return true;
        }

        return IsValid(email);
    }

    public static implicit operator string(Email email) => email.Value;

    public override string ToString() => Value;

    protected override IEnumerable<object> GetAtomicValues()
    {
        yield return Value;
    }
}
