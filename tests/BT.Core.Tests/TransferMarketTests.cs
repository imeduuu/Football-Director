using System;
using System.Collections.Generic;
using System.Linq;
using BT.Core.Domain;
using Xunit;
using PlayerAttribute = BT.Core.Domain.Attribute;

namespace BT.Core.Tests;

public sealed class TransferMarketTests
{
    [Fact]
    public void SignsFreeAgentWithoutTransferFeeAndCreatesBasicContract()
    {
        var club = CreateClub("buyer", transferBudget: 500, weeklyWageBudget: 1000);
        var freeAgent = CreatePlayer("player", contract: null);
        var offer = new ContractOffer(250, 3);

        var transaction = TransferMarket.SignFreeAgent(club, freeAgent, Position.Striker, offer, 500);

        Assert.Same(club, transaction.UpdatedBuyer);
        Assert.Null(transaction.UpdatedSeller);
        Assert.Equal(0, transaction.TransferFee);
        Assert.Equal(750, transaction.BuyerWeeklyWageBill);
        Assert.Equal("buyer", transaction.Registration.ClubId);
        Assert.Equal("player", transaction.UpdatedPlayer.Id);
        Assert.Equal(250, transaction.UpdatedPlayer.Contract!.WeeklyWage);
        Assert.Equal(3, transaction.UpdatedPlayer.Contract.DurationYears);
        Assert.Null(transaction.UpdatedPlayer.Contract.PromisedRole);
        Assert.Equal(0, transaction.UpdatedPlayer.Contract.SigningBonus);
        Assert.Null(freeAgent.Contract);
    }

    [Fact]
    public void DirectOfferChangesNoStateUntilAcceptedThenUpdatesBothClubsAndPlayer()
    {
        var buyer = CreateClub("buyer", transferBudget: 800, weeklyWageBudget: 1000);
        var seller = CreateClub("seller", transferBudget: 100, weeklyWageBudget: 1000);
        var player = CreatePlayer("player", new Contract(100, 2));
        var registration = new ClubRegistration(player.Id, seller.Id, Position.Striker);
        var contract = new ContractOffer(300, 4);

        var offer = TransferMarket.MakeDirectOffer(buyer, seller, player, registration, Position.Striker,
            250, contract, currentBuyerWeeklyWageBill: 500);

        Assert.Equal(800, buyer.TransferBudget);
        Assert.Equal(100, seller.TransferBudget);
        Assert.Equal(100, player.Contract!.WeeklyWage);

        var transaction = TransferMarket.AcceptDirectOffer(offer, buyer, seller, player, registration,
            currentBuyerWeeklyWageBill: 500, currentSellerWeeklyWageBill: 400);

        Assert.Equal(550, transaction.UpdatedBuyer.TransferBudget);
        Assert.Equal(350, transaction.UpdatedSeller!.TransferBudget);
        Assert.Equal(800, transaction.BuyerWeeklyWageBill);
        Assert.Equal(300, transaction.SellerWeeklyWageBill);
        Assert.Equal(300, transaction.UpdatedPlayer.Contract!.WeeklyWage);
        Assert.Equal(4, transaction.UpdatedPlayer.Contract.DurationYears);
        Assert.Equal("buyer", transaction.Registration.ClubId);
        Assert.Equal(250, transaction.TransferFee);
    }

    [Fact]
    public void RejectsOfferAndFreeAgentSigningWhenBudgetsAreExceeded()
    {
        var buyer = CreateClub("buyer", transferBudget: 200, weeklyWageBudget: 500);
        var seller = CreateClub("seller", transferBudget: 100, weeklyWageBudget: 500);
        var contractedPlayer = CreatePlayer("contracted", new Contract(100, 2));
        var registration = new ClubRegistration(contractedPlayer.Id, seller.Id, Position.Striker);

        Assert.Throws<InvalidOperationException>(() => TransferMarket.MakeDirectOffer(buyer, seller,
            contractedPlayer, registration, Position.Striker, 201, new ContractOffer(100, 1), 0));
        Assert.Throws<InvalidOperationException>(() => TransferMarket.MakeDirectOffer(buyer, seller,
            contractedPlayer, registration, Position.Striker, 100, new ContractOffer(100, 1), 401));
        Assert.Throws<InvalidOperationException>(() => TransferMarket.SignFreeAgent(buyer,
            CreatePlayer("free", null), Position.Striker, new ContractOffer(100, 1), 401));
    }

    [Fact]
    public void ValidatesContractDurationAndRequiresFreeAgentForFreeSigning()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ContractOffer(100, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ContractOffer(100, 6));

        var club = CreateClub("club", transferBudget: 100, weeklyWageBudget: 500);
        Assert.Throws<ArgumentException>(() => TransferMarket.SignFreeAgent(club,
            CreatePlayer("contracted", new Contract(100, 1)), Position.Striker,
            new ContractOffer(100, 1), 0));
    }

    private static Club CreateClub(string id, long transferBudget, long weeklyWageBudget) =>
        new(id, id, "Lumenia", SquadProfile.Favorite, 50, "#110001", "#220001",
            20000, transferBudget, weeklyWageBudget, Array.Empty<Staff>());

    private static Player CreatePlayer(string id, Contract? contract) =>
        new(id,
            Enum.GetValues(typeof(PlayerAttribute)).Cast<PlayerAttribute>().ToDictionary(attribute => attribute, _ => 50),
            Enum.GetValues(typeof(HiddenAttribute)).Cast<HiddenAttribute>().ToDictionary(attribute => attribute, _ => 50),
            25, "Lumenia", new[] { Position.Striker }, contract);
}
