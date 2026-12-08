using System.Net;
using Aspire.Hosting.ApplicationModel;
using Microsoft.EntityFrameworkCore;
using RoomBooking.Testing;
using RoomBooking.ServiceDefaults;
using RoomBooking.Data.Entities.Rooms;
using RoomBooking.IntegrationTests.Seeders;
using RoomBooking.WebAPI.Features.Rooms.Dtos;
using RoomBooking.WebAPI.Features.Search;
using RoomBooking.WebAPI.Features.Bookings.GetActiveBookings;
using RoomBooking.WebAPI.Features.Search.RebuildRoomSearchIndex;

namespace RoomBooking.IntegrationTests.Features.Search;

/// <summary>
/// Room search through the Web API against the AppHost's Meilisearch. Every test resets the database, adds its rooms and rebuilds
/// the index as an administrator, so the index holds exactly the test's rooms.
/// </summary>
[ClassDataSource<AppFixture>(Shared = SharedType.PerTestSession)]
public sealed class RoomSearchTests(AppFixture thisApp)
{
    /// <summary>The rooms of the Definition of Done: only the first one seats 8 and has both a camera and a screen.</summary>
    private async ValueTask<(RoomEntity Orbita, RoomEntity Small, RoomEntity ScreenOnly)> AddDefinitionOfDoneRoomsAsync(CancellationToken cancellationToken)
    {
        RoomEntity orbita = await thisApp.AddRoomAsync(false, cancellationToken, "Орбіта", 10, RoomEquipmentCode.Camera, RoomEquipmentCode.Screen);
        RoomEntity small = await thisApp.AddRoomAsync(false, cancellationToken, "Комета", 6, RoomEquipmentCode.Camera, RoomEquipmentCode.Screen);
        RoomEntity screenOnly = await thisApp.AddRoomAsync(false, cancellationToken, "Галактика", 12, RoomEquipmentCode.Screen);
        return (orbita, small, screenOnly);
    }

    private async ValueTask<int> RebuildAsync(CancellationToken cancellationToken)
    {
        (HttpResponseMessage message, RebuildRoomSearchIndexResponse? response) = await thisApp.HttpClient.SendRebuildRoomSearchIndexAndReadAsync(cancellationToken);
        using(message)
        {
            await message.ShouldHaveStatusAsync(HttpStatusCode.OK);
            return response!.Rooms;
        }
    }

    private async ValueTask<RoomDto[]> SearchAsync(CancellationToken cancellationToken, string? q = null, int? minCapacity = null, params RoomEquipmentCode[] equipment)
    {
        (HttpResponseMessage message, RoomDto[]? rooms) = await thisApp.HttpClient.SendSearchRoomsAndReadAsync(cancellationToken, q, minCapacity, equipment);
        using(message)
        {
            await message.ShouldHaveStatusAsync(HttpStatusCode.OK);
            return rooms!;
        }
    }

    [Test]
    public async ValueTask Search_ShouldReturnOnlyRoomWithCapacityAndAllEquipment(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        await thisApp.AddAdminAndLoginAsync(cancellationToken);
        (RoomEntity orbita, _, _) = await AddDefinitionOfDoneRoomsAsync(cancellationToken);
        await RebuildAsync(cancellationToken);

        //Act
        RoomDto[] rooms = await SearchAsync(cancellationToken, minCapacity: 8, equipment: [RoomEquipmentCode.Camera, RoomEquipmentCode.Screen]);

        //Assert: the 6-seat room and the room with only a screen are not there.
        await Assert.That(rooms.Select(room => room.Id)).IsEquivalentTo([orbita.Id]);
        await Assert.That(rooms[0].Capacity).IsEqualTo(10);
        await Assert.That(rooms[0].Equipment).IsEquivalentTo([RoomEquipmentCode.Camera, RoomEquipmentCode.Screen]);
    }

    [Test]
    public async ValueTask Search_ShouldFindRoom_WhenNameHasTypo(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        await thisApp.AddAdminAndLoginAsync(cancellationToken);
        (RoomEntity orbita, _, _) = await AddDefinitionOfDoneRoomsAsync(cancellationToken);
        await RebuildAsync(cancellationToken);

        //Act
        RoomDto[] rooms = await SearchAsync(cancellationToken, q: "Орбта");

        //Assert
        await Assert.That(rooms.Select(room => room.Name)).IsEquivalentTo([orbita.Name]);
    }

    [Test]
    public async ValueTask Rebuild_ShouldNotDuplicateRooms_WhenRunAgain(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        await thisApp.AddAdminAndLoginAsync(cancellationToken);
        await AddDefinitionOfDoneRoomsAsync(cancellationToken);

        //Act
        int first = await RebuildAsync(cancellationToken);
        RoomDto[] afterFirst = await SearchAsync(cancellationToken);
        int second = await RebuildAsync(cancellationToken);
        RoomDto[] afterSecond = await SearchAsync(cancellationToken);
        RoomDto[] orbita = await SearchAsync(cancellationToken, q: "Орбта");

        //Assert
        await Assert.That(first).IsEqualTo(3);
        await Assert.That(second).IsEqualTo(3);
        await Assert.That(afterFirst.Length).IsEqualTo(3);
        await Assert.That(afterSecond.Select(room => room.Id)).IsEquivalentTo(afterFirst.Select(room => room.Id));
        await Assert.That(orbita.Length).IsEqualTo(1);
    }

    [Test]
    public async ValueTask Rebuild_ShouldFollowChangedAndDeletedRooms(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        await thisApp.AddAdminAndLoginAsync(cancellationToken);
        (RoomEntity orbita, RoomEntity small, RoomEntity screenOnly) = await AddDefinitionOfDoneRoomsAsync(cancellationToken);
        await RebuildAsync(cancellationToken);

        //Act: the small room gets more seats, the screen-only room gets a camera, Орбіта is deleted.
        await thisApp.ExecuteDbContextAsync(async db =>
        {
            await db.Rooms.Where(room => room.Id == small.Id).ExecuteUpdateAsync(set => set.SetProperty(room => room.Capacity, 8), cancellationToken);
            await db.AddAsync(new RoomEquipmentEntity { RoomId = screenOnly.Id, Code = RoomEquipmentCode.Camera }, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            await db.Rooms.Where(room => room.Id == orbita.Id).ExecuteDeleteAsync(cancellationToken);
        });
        RoomDto[] beforeRebuild = await SearchAsync(cancellationToken, minCapacity: 8, equipment: [RoomEquipmentCode.Camera, RoomEquipmentCode.Screen]);
        int count = await RebuildAsync(cancellationToken);
        RoomDto[] afterRebuild = await SearchAsync(cancellationToken, minCapacity: 8, equipment: [RoomEquipmentCode.Camera, RoomEquipmentCode.Screen]);
        RoomDto[] deleted = await SearchAsync(cancellationToken, q: "Орбіта");

        //Assert: the index is a copy made at rebuild time.
        await Assert.That(beforeRebuild.Select(room => room.Id)).IsEquivalentTo([orbita.Id]);
        await Assert.That(count).IsEqualTo(2);
        await Assert.That(afterRebuild.Select(room => room.Id)).IsEquivalentTo([small.Id, screenOnly.Id]);
        await Assert.That(deleted).IsEmpty();
    }

    [Test]
    public async ValueTask Search_ShouldReturnValidationProblem_WhenParametersAreInvalid(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);

        //Act
        using HttpResponseMessage response = await thisApp.HttpClient.SendSearchRoomsAsync(null, 0, ["Camera", "Projector"], cancellationToken);

        //Assert
        await response.ShouldHaveStatusAsync(HttpStatusCode.UnprocessableEntity);
        string body = await response.Content.ReadAsStringAsync(cancellationToken);
        await Assert.That(body).Contains("minCapacity").And.Contains("equipment[1]");
    }

    [Test]
    public async ValueTask Rebuild_ShouldRequireAdminRole(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);

        //Act
        using HttpResponseMessage anonymous = await thisApp.HttpClient.SendRebuildRoomSearchIndexAsync(cancellationToken);
        await thisApp.AddUserAndLoginAsync(cancellationToken);
        using HttpResponseMessage regularUser = await thisApp.HttpClient.SendRebuildRoomSearchIndexAsync(cancellationToken);
        await thisApp.AddAccountantAndLoginAsync(cancellationToken);
        using HttpResponseMessage accountant = await thisApp.HttpClient.SendRebuildRoomSearchIndexAsync(cancellationToken);

        //Assert
        await anonymous.ShouldHaveStatusAsync(HttpStatusCode.Unauthorized);
        await regularUser.ShouldHaveStatusAsync(HttpStatusCode.Forbidden);
        await accountant.ShouldHaveStatusAsync(HttpStatusCode.Forbidden);
    }

    /// <summary>
    /// Stops the Meilisearch container: search answers 503 while the schedule and new bookings keep working. Meilisearch is started
    /// again at the end, also when the test fails, so the tests after it can search.
    /// </summary>
    [Test]
    [NotInParallel]
    public async ValueTask Search_ShouldReturn503AndBookingsKeepWorking_WhenMeilisearchIsStopped(CancellationToken cancellationToken)
    {
        //Arrange
        await thisApp.ResetAsync(cancellationToken);
        await thisApp.AddAdminAndLoginAsync(cancellationToken);
        RoomEntity room = await thisApp.AddRoomAsync(true, cancellationToken, "Орбіта", 10, RoomEquipmentCode.Camera, RoomEquipmentCode.Screen);
        await RebuildAsync(cancellationToken);

        await thisApp.ExecuteResourceCommandAsync(AppHostResources.Meilisearch, KnownResourceCommands.StopCommand, KnownResourceStates.Exited, cancellationToken);
        try
        {
            //Act
            using HttpResponseMessage search = await thisApp.HttpClient.SendSearchRoomsAsync(cancellationToken, q: "Орбіта");
            using HttpResponseMessage rebuild = await thisApp.HttpClient.SendRebuildRoomSearchIndexAsync(cancellationToken);
            using HttpResponseMessage create = await thisApp.HttpClient.SendCreateBookingAsync(TestCommands.CreateBooking(room.Id), cancellationToken);
            GetActiveBookingsQuery schedule = new(room.Id, DateOnly.FromDateTime(TestBookings.DefaultStart.UtcDateTime));
            using HttpResponseMessage active = await thisApp.HttpClient.SendGetActiveBookingsAsync(schedule, cancellationToken);
            using HttpResponseMessage health = await thisApp.HttpClient.GetAsync("/health", cancellationToken);

            //Assert
            await search.ShouldHaveStatusAsync(HttpStatusCode.ServiceUnavailable);
            await Assert.That(await search.Content.ReadAsStringAsync(cancellationToken)).Contains(SearchErrors.UnavailableErrorCode);
            await rebuild.ShouldHaveStatusAsync(HttpStatusCode.ServiceUnavailable);
            await create.ShouldHaveStatusAsync(HttpStatusCode.OK);
            await active.ShouldHaveStatusAsync(HttpStatusCode.OK);
            await health.ShouldHaveStatusAsync(HttpStatusCode.OK);
        }
        finally
        {
            await thisApp.ExecuteResourceCommandAsync(AppHostResources.Meilisearch, KnownResourceCommands.StartCommand, KnownResourceStates.Running, cancellationToken);
        }

        //Search works again once Meilisearch answers and the index is rebuilt (a restarted test container may have lost its data).
        await WaitForRebuildAsync(cancellationToken);
        RoomDto[] rooms = await SearchAsync(cancellationToken, q: "Орбта");
        await Assert.That(rooms.Select(found => found.Id)).IsEquivalentTo([room.Id]);
    }

    /// <summary>A started container takes a moment to answer HTTP, so the rebuild is retried while it answers 503.</summary>
    private async ValueTask WaitForRebuildAsync(CancellationToken cancellationToken)
    {
        DateTime timeoutAt = DateTime.UtcNow.AddMinutes(1);
        while(true)
        {
            using HttpResponseMessage response = await thisApp.HttpClient.SendRebuildRoomSearchIndexAsync(cancellationToken);
            if(response.StatusCode != HttpStatusCode.ServiceUnavailable || DateTime.UtcNow >= timeoutAt)
            {
                await response.ShouldHaveStatusAsync(HttpStatusCode.OK);
                return;
            }
            await Task.Delay(TimeSpan.FromMilliseconds(500), cancellationToken);
        }
    }
}
