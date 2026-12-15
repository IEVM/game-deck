using GameDeck.Core.Activity;
using GameDeck.Core.Capacity;
using GameDeck.Core.Containers;
using GameDeck.Core.Servers;
using GameDeck.Testing;

namespace GameDeck.Core.Tests.Capacity;

/// <summary>Exclusive groups: of the servers that share one, only one runs at a time.</summary>
public sealed partial class ServerCapacityTests
{
    [Fact]
    public async Task The_owner_puts_a_server_in_an_exclusive_group_and_it_is_logged()
    {
        var valheim = await AdoptAsync("Valheim");

        (await GroupAsync(_owner, valheim.Id, "  Survival ")).Succeeded.ShouldBeTrue();
        (await GroupAsync(_owner, valheim.Id, "Survival")).Succeeded.ShouldBeTrue();
        (await ServerAsync(valheim)).ExclusiveGroup.ShouldBe("Survival");

        (await GroupAsync(_owner, valheim.Id, " ")).Succeeded.ShouldBeTrue();
        (await ServerAsync(valheim)).ExclusiveGroup.ShouldBeNull();

        var changes = (await ActivityAsync()).Where(entry => entry.Action == ActivityAction.ServerGroupChanged).ToList();
        changes.Select(entry => entry.Details).ShouldBe(["none", "Survival"]);
        changes.ShouldAllBe(entry => entry.SubjectName == "Valheim");
    }

    [Fact]
    public async Task Only_the_owner_names_a_group_of_up_to_64_characters()
    {
        var valheim = await AdoptAsync("Valheim");
        var (friend, _) = await _services.CreateFriendAsync(_owner, "anna");

        (await GroupAsync(friend, valheim.Id, "Survival")).Error.ShouldBe(ServerErrors.OwnerOnly);
        (await GroupAsync(_owner, valheim.Id, new string('x', 65))).Error.ShouldBe(CapacityErrors.InvalidGroup);
        (await GroupAsync(_owner, valheim.Id, "Sur\tvival")).Error.ShouldBe(CapacityErrors.InvalidGroup);
        (await GroupAsync(_owner, ServerId.New(), "Survival")).Error.ShouldBe(ServerErrors.NotFound);
        (await GroupAsync(_owner, valheim.Id, new string('x', 64))).Succeeded.ShouldBeTrue();
    }

    [Fact]
    public async Task A_server_does_not_start_while_another_of_its_group_runs()
    {
        await AdoptAsync("Valheim", ContainerState.Running, plan: 2, group: "Survival");
        var enshrouded = await AdoptAsync("Enshrouded", ContainerState.Exited, plan: 2, group: "survival");
        var minecraft = await AdoptAsync("Minecraft", ContainerState.Exited, plan: 2, group: "Blocks");
        var terraria = await AdoptAsync("Terraria", ContainerState.Exited, plan: 2);
        var (friend, _) = await _services.CreateFriendAsync(_owner, "anna");

        var refused = await ControlAsync(control => control.StartAsync(friend, enshrouded.Id, Cancellation));

        refused.Error.ShouldBe(CapacityErrors.GroupTaken("Enshrouded", "survival", "Valheim"));
        refused.Error!.Message.ShouldBe("Enshrouded is in the exclusive group survival with Valheim, which is running. Only one of them runs at a time, so stop Valheim first.");
        (await ControlAsync(control => control.StartAsync(_owner, enshrouded.Id, Cancellation))).Error!.Code.ShouldBe(CapacityErrors.GroupTakenCode);
        (await ControlAsync(control => control.StartAsync(friend, minecraft.Id, Cancellation))).Succeeded.ShouldBeTrue();
        (await ControlAsync(control => control.StartAsync(friend, terraria.Id, Cancellation))).Succeeded.ShouldBeTrue();
        await FinishedAsync(minecraft);
        await FinishedAsync(terraria);
    }

    [Fact]
    public async Task A_running_member_restarts_and_a_stopped_group_lets_one_start()
    {
        var valheim = await AdoptAsync("Valheim", ContainerState.Running, group: "Survival");
        var enshrouded = await AdoptAsync("Enshrouded", ContainerState.Exited, group: "Survival");

        (await ControlAsync(control => control.RestartAsync(_owner, valheim.Id, Cancellation))).Succeeded.ShouldBeTrue();
        await FinishedAsync(valheim);
        (await ControlAsync(control => control.StopAsync(_owner, valheim.Id, Cancellation))).Succeeded.ShouldBeTrue();
        await FinishedAsync(valheim);

        (await ControlAsync(control => control.StartAsync(_owner, enshrouded.Id, Cancellation))).Succeeded.ShouldBeTrue();
    }

    [Fact]
    public async Task A_start_still_in_progress_takes_its_group()
    {
        var valheim = await AdoptAsync("Valheim", ContainerState.Exited, group: "Survival");
        var enshrouded = await AdoptAsync("Enshrouded", ContainerState.Exited, group: "Survival");
        _runtime.Starting.Close();

        (await ControlAsync(control => control.StartAsync(_owner, valheim.Id, Cancellation))).Succeeded.ShouldBeTrue();
        await Eventually.TrueAsync(() => _runtime.Starting.Waiting == 1);

        var refused = await ControlAsync(control => control.StartAsync(_owner, enshrouded.Id, Cancellation));
        refused.Error.ShouldBe(CapacityErrors.GroupTaken("Enshrouded", "Survival", "Valheim"));

        _runtime.Starting.Open();
        await FinishedAsync(valheim);
    }

    [Fact]
    public async Task The_group_is_named_before_the_RAM_and_the_owner_overrides_both_at_once()
    {
        await AdoptAsync("Valheim", ContainerState.Running, plan: 8, group: "Survival");
        var enshrouded = await AdoptAsync("Enshrouded", ContainerState.Exited, plan: 4, group: "Survival");

        var refused = await ControlAsync(control => control.StartAsync(_owner, enshrouded.Id, Cancellation));
        var started = await ControlAsync(control => control.StartBeyondCapacityAsync(_owner, enshrouded.Id, Cancellation));

        refused.Error!.Code.ShouldBe(CapacityErrors.GroupTakenCode);
        started.Succeeded.ShouldBeTrue();
        await FinishedAsync(enshrouded);
        (await LatestActivityAsync()).Details
            .ShouldBe("alongside Valheim of the exclusive group Survival; beyond the planned RAM: it needs 4 GiB, 2 GiB was free");
    }

    [Fact]
    public async Task Starting_anyway_alongside_a_group_member_notes_only_the_group()
    {
        await AdoptAsync("Valheim", ContainerState.Running, group: "Survival");
        var enshrouded = await AdoptAsync("Enshrouded", ContainerState.Exited, group: "Survival");

        (await ControlAsync(control => control.StartBeyondCapacityAsync(_owner, enshrouded.Id, Cancellation))).Succeeded.ShouldBeTrue();

        await FinishedAsync(enshrouded);
        (await LatestActivityAsync()).Details.ShouldBe("alongside Valheim of the exclusive group Survival");
    }

    [Fact]
    public void A_server_shares_its_group_with_others_ignoring_case_but_not_with_itself()
    {
        var valheim = new ServerSummary(ServerId.New(), "Valheim", "valheim", default, ExclusiveGroup: "Survival");
        var enshrouded = valheim with { Id = ServerId.New(), Name = "Enshrouded", ExclusiveGroup = "SURVIVAL" };
        var minecraft = valheim with { Id = ServerId.New(), Name = "Minecraft", ExclusiveGroup = null };

        valheim.SharesGroupWith(enshrouded).ShouldBeTrue();
        valheim.SharesGroupWith(valheim).ShouldBeFalse();
        valheim.SharesGroupWith(minecraft).ShouldBeFalse();
        minecraft.SharesGroupWith(minecraft with { Id = ServerId.New() }).ShouldBeFalse();
    }

    private Task<Result> GroupAsync(Actor actor, ServerId id, string? group) =>
        WithAsync(capacity => capacity.SetExclusiveGroupAsync(actor, id, group, Cancellation));
}
