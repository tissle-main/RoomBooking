using RoomBooking.Data.Entities.RefreshTokens;
using RoomBooking.WebAPI.Features.Auth.Services;

namespace RoomBooking.UnitTests.Features.Auth;

public sealed class RefreshTokenGeneratorTests
{
    private const string Base64Characters = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/=";

    public RefreshTokenGenerator Generator { get; } = new();

    [Test]
    [Arguments(16)]
    [Arguments(RefreshTokenEntityConstraints.ValueMaxLength)]
    public async ValueTask GenerateToken_ShouldReturnRequestedLength(int length, CancellationToken cancellationToken)
    {
        //Act
        string token = await Generator.GenerateTokenAsync(length, cancellationToken);

        //Assert
        await Assert.That(token.Length).IsEqualTo(length);
    }

    [Test]
    public async ValueTask GenerateToken_ShouldUseOnlyBase64Characters(CancellationToken cancellationToken)
    {
        //Act
        string token = await Generator.GenerateTokenAsync(RefreshTokenEntityConstraints.ValueMaxLength, cancellationToken);

        //Assert
        await Assert.That(token.All(Base64Characters.Contains)).IsTrue();
    }

    [Test]
    public async ValueTask GenerateToken_ShouldReturnDifferentTokens(CancellationToken cancellationToken)
    {
        //Act
        string first = await Generator.GenerateTokenAsync(RefreshTokenEntityConstraints.ValueMaxLength, cancellationToken);
        string second = await Generator.GenerateTokenAsync(RefreshTokenEntityConstraints.ValueMaxLength, cancellationToken);

        //Assert
        await Assert.That(second).IsNotEqualTo(first);
    }
}
