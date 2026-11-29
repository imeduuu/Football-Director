using System;
using System.Linq;

namespace BT.Core.Domain;

/// <summary>Explicit salary and duration terms for a Phase 1 player offer.</summary>
public sealed class ContractOffer
{
    public ContractOffer(long weeklyWage, int durationYears)
    {
        WeeklyWage = weeklyWage >= 0 ? weeklyWage : throw new ArgumentOutOfRangeException(nameof(weeklyWage));
        DurationYears = durationYears is >= 1 and <= 5 ? durationYears : throw new ArgumentOutOfRangeException(nameof(durationYears));
    }

    public long WeeklyWage { get; }
    public int DurationYears { get; }

    internal Contract ToContract() => new(WeeklyWage, DurationYears);
}

/// <summary>A direct, cash-only transfer offer. Creating it does not change club or player state.</summary>
public sealed class DirectTransferOffer
{
    internal DirectTransferOffer(string buyerClubId, string sellerClubId, string playerId,
        Position registrationPosition, long transferFee, ContractOffer contract)
    {
        BuyerClubId = buyerClubId;
        SellerClubId = sellerClubId;
        PlayerId = playerId;
        RegistrationPosition = registrationPosition;
        TransferFee = transferFee;
        Contract = contract;
    }

    public string BuyerClubId { get; }
    public string SellerClubId { get; }
    public string PlayerId { get; }
    public Position RegistrationPosition { get; }
    public long TransferFee { get; }
    public ContractOffer Contract { get; }
}

/// <summary>The updated domain values and weekly wage bills after a completed signing.</summary>
public sealed class MarketTransaction
{
    internal MarketTransaction(Club buyer, Club? seller, Player player, ClubRegistration registration,
        long transferFee, long buyerWeeklyWageBill, long? sellerWeeklyWageBill)
    {
        UpdatedBuyer = buyer;
        UpdatedSeller = seller;
        UpdatedPlayer = player;
        Registration = registration;
        TransferFee = transferFee;
        BuyerWeeklyWageBill = buyerWeeklyWageBill;
        SellerWeeklyWageBill = sellerWeeklyWageBill;
    }

    public Club UpdatedBuyer { get; }
    public Club? UpdatedSeller { get; }
    public Player UpdatedPlayer { get; }
    public ClubRegistration Registration { get; }
    public long TransferFee { get; }
    public long BuyerWeeklyWageBill { get; }
    public long? SellerWeeklyWageBill { get; }
}

/// <summary>Phase 1 market operations using caller-supplied prices and no valuation formulas.</summary>
public static class TransferMarket
{
    /// <summary>Signs a player without a contract for no transfer fee.</summary>
    public static MarketTransaction SignFreeAgent(Club buyer, Player player, Position registrationPosition,
        ContractOffer contract, long currentWeeklyWageBill)
    {
        if (buyer is null) throw new ArgumentNullException(nameof(buyer));
        if (player is null) throw new ArgumentNullException(nameof(player));
        if (contract is null) throw new ArgumentNullException(nameof(contract));
        if (player.Contract is not null) throw new ArgumentException("Only a player without a contract is a free agent.", nameof(player));
        ValidatePosition(player, registrationPosition);
        var buyerBill = AddWageWithinBudget(buyer, currentWeeklyWageBill, contract.WeeklyWage);
        var signedPlayer = player.WithContract(contract.ToContract());
        var registration = new ClubRegistration(player.Id, buyer.Id, registrationPosition);
        return new MarketTransaction(buyer, null, signedPlayer, registration, 0, buyerBill, null);
    }

    /// <summary>Creates a direct offer without reserving or changing any budget.</summary>
    public static DirectTransferOffer MakeDirectOffer(Club buyer, Club seller, Player player,
        ClubRegistration currentRegistration, Position registrationPosition, long transferFee,
        ContractOffer contract, long currentBuyerWeeklyWageBill)
    {
        ValidateTransferContext(buyer, seller, player, currentRegistration, registrationPosition);
        if (transferFee < 0) throw new ArgumentOutOfRangeException(nameof(transferFee));
        if (contract is null) throw new ArgumentNullException(nameof(contract));
        if (transferFee > buyer.TransferBudget)
            throw new InvalidOperationException("The transfer fee exceeds the buyer's transfer budget.");
        AddWageWithinBudget(buyer, currentBuyerWeeklyWageBill, contract.WeeklyWage);
        return new DirectTransferOffer(buyer.Id, seller.Id, player.Id, registrationPosition, transferFee, contract);
    }

    /// <summary>Completes a previously made offer after the seller accepts it.</summary>
    public static MarketTransaction AcceptDirectOffer(DirectTransferOffer offer, Club buyer, Club seller,
        Player player, ClubRegistration currentRegistration, long currentBuyerWeeklyWageBill,
        long currentSellerWeeklyWageBill)
    {
        if (offer is null) throw new ArgumentNullException(nameof(offer));
        ValidateTransferContext(buyer, seller, player, currentRegistration, offer.RegistrationPosition);
        if (!string.Equals(offer.BuyerClubId, buyer.Id, StringComparison.Ordinal) ||
            !string.Equals(offer.SellerClubId, seller.Id, StringComparison.Ordinal) ||
            !string.Equals(offer.PlayerId, player.Id, StringComparison.Ordinal))
            throw new ArgumentException("The offer does not match the supplied clubs and player.", nameof(offer));
        if (offer.TransferFee > buyer.TransferBudget)
            throw new InvalidOperationException("The transfer fee exceeds the buyer's current transfer budget.");

        var buyerBill = AddWageWithinBudget(buyer, currentBuyerWeeklyWageBill, offer.Contract.WeeklyWage);
        if (currentSellerWeeklyWageBill < player.Contract!.WeeklyWage)
            throw new ArgumentOutOfRangeException(nameof(currentSellerWeeklyWageBill), "The seller's wage bill cannot be lower than this player's wage.");
        var sellerBill = currentSellerWeeklyWageBill - player.Contract.WeeklyWage;
        var buyerTransferBudget = buyer.TransferBudget - offer.TransferFee;
        var sellerTransferBudget = checked(seller.TransferBudget + offer.TransferFee);
        var updatedBuyer = buyer.WithBudgets(buyerTransferBudget);
        var updatedSeller = seller.WithBudgets(sellerTransferBudget);
        var updatedPlayer = player.WithContract(offer.Contract.ToContract());
        var registration = new ClubRegistration(player.Id, buyer.Id, offer.RegistrationPosition);
        return new MarketTransaction(updatedBuyer, updatedSeller, updatedPlayer, registration,
            offer.TransferFee, buyerBill, sellerBill);
    }

    private static void ValidateTransferContext(Club buyer, Club seller, Player player,
        ClubRegistration registration, Position registrationPosition)
    {
        if (buyer is null) throw new ArgumentNullException(nameof(buyer));
        if (seller is null) throw new ArgumentNullException(nameof(seller));
        if (player is null) throw new ArgumentNullException(nameof(player));
        if (registration is null) throw new ArgumentNullException(nameof(registration));
        if (string.Equals(buyer.Id, seller.Id, StringComparison.Ordinal))
            throw new ArgumentException("A club cannot make a transfer offer to itself.", nameof(seller));
        if (player.Contract is null)
            throw new ArgumentException("Direct transfer offers require a player under contract.", nameof(player));
        if (!string.Equals(registration.PlayerId, player.Id, StringComparison.Ordinal) ||
            !string.Equals(registration.ClubId, seller.Id, StringComparison.Ordinal) ||
            registration.LoanFromClubId is not null)
            throw new ArgumentException("The player must be registered to the selling club.", nameof(registration));
        ValidatePosition(player, registrationPosition);
    }

    private static void ValidatePosition(Player player, Position position)
    {
        if (!Enum.IsDefined(typeof(Position), position) || !player.Positions.Contains(position))
            throw new ArgumentException("The registration position must be one of the player's positions.", nameof(position));
    }

    private static long AddWageWithinBudget(Club club, long currentWeeklyWageBill, long offeredWeeklyWage)
    {
        if (currentWeeklyWageBill < 0) throw new ArgumentOutOfRangeException(nameof(currentWeeklyWageBill));
        long updatedBill;
        try
        {
            updatedBill = checked(currentWeeklyWageBill + offeredWeeklyWage);
        }
        catch (OverflowException exception)
        {
            throw new InvalidOperationException("The resulting weekly wage bill exceeds the supported currency range.", exception);
        }
        if (updatedBill > club.WeeklyWageBudget)
            throw new InvalidOperationException("The resulting weekly wage bill exceeds the club's weekly wage budget.");
        return updatedBill;
    }
}
