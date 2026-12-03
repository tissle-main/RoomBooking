using RoomBooking.Data;
using Microsoft.EntityFrameworkCore;

namespace RoomBooking.UnitTests.Data;

public sealed class MigrationsTests
{
    /// <summary>
    /// Fails when an entity or its configuration changed without a new migration. The check compares the model with the
    /// migrations' model snapshot and does not connect to the database.
    /// </summary>
    [Test]
    public async ValueTask Migrations_ShouldMatchTheModel()
    {
        //Arrange
        DbContextOptions<AppDbContext> options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer("Server=unused;Database=unused")
            .Options;
        await using AppDbContext db = new(options);

        //Act
        bool hasPendingChanges = db.Database.HasPendingModelChanges();

        //Assert
        await Assert.That(hasPendingChanges).IsFalse();
    }
}
