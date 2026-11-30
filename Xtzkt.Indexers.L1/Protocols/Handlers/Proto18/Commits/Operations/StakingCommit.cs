using System.Numerics;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Xtzkt.Data.Models;
using Xtzkt.Data.Models.Operations.Abstract;
using Xtzkt.Indexers.Common.Extensions;

namespace Xtzkt.Indexers.L1.Protocols.Proto18
{
    class StakingCommit(ProtocolHandler protocol) : ProtocolCommit(protocol)
    {
        #region static
        public static bool ValidateParameters(string entrypoint, string src, string dst) => entrypoint switch
        {
            "stake" => src == dst,
            "unstake" => src == dst,
            "finalize_unstake" => true,
            _ => false
        };
        #endregion

        public async Task Apply(L1Block block, byte[] opHash, JsonElement content)
        {
            #region init
            var sender = (await Cache.Addresses.GetExistingAsync(content.RequiredString("source")) as L1User)!;
            var staker = (await Cache.Addresses.GetOrCreateAsync(content.RequiredString("destination"), block) as L1User)!;
            var stakerBaker = staker as L1Baker ?? Cache.Addresses.GetBaker(staker.BakerId);

            var result = content.Required("metadata").Required("operation_result");
            var operation = new StakingOperation
            {
                Id = Cache.Chain.NextOperationId(),
                ChainId = block.ChainId,
                Hash = opHash,
                Level = block.Level,
                Timestamp = block.Timestamp,
                BakerFee = content.RequiredInt64("fee"),
                Counter = content.RequiredInt32("counter"),
                GasLimit = content.RequiredInt32("gas_limit"),
                StorageLimit = content.RequiredInt32("storage_limit"),
                SenderId = sender.Id,
                StakerId = staker.Id,
                Action = content.Required("parameters").RequiredString("entrypoint") switch
                {
                    "stake" => StakingAction.Stake,
                    "unstake" => StakingAction.Unstake,
                    "finalize_unstake" => StakingAction.Finalize,
                    _ => throw new NotImplementedException()
                },
                RequestedAmount = content.RequiredInt64("amount"),
                Status = result.RequiredString("status") switch
                {
                    "applied" => OperationStatus.Applied,
                    "backtracked" => OperationStatus.Backtracked,
                    "failed" => OperationStatus.Failed,
                    "skipped" => OperationStatus.Skipped,
                    _ => throw new NotImplementedException()
                },
                Errors = result.TryGetProperty("errors", out var errors)
                    ? OperationErrors.Parse(content, errors)
                    : null,
                GasUsed = (int)(((result.OptionalInt64("consumed_milligas") ?? 0) + 999) / 1000),
                AllocationFee = null,
                StorageFee = null,
                StorageUsed = 0
            };
            #endregion

            #region apply operation
            Db.TryAttach(sender);
            PayFee(sender, operation.BakerFee);
            sender.Counter = operation.Counter;
            sender.StakingOpsCount++;

            if (staker != sender)
            {
                Db.TryAttach(staker);
                staker.StakingOpsCount++;
            }

            block.GasUsed += operation.GasUsed;
            block.Operations |= L1Operations.Staking;

            Cache.Chain.Get().StakingOpsCount++;
            #endregion

            #region apply result
            if (operation.Status == OperationStatus.Applied)
            {
                if (result.TryGetProperty("balance_updates", out var balanceUpdates))
                {
                    var updates = await ParseStakingUpdates(block, operation, [.. balanceUpdates.EnumerateArray()]);
                    await new StakingUpdateCommit(Proto).Apply(updates);

                    operation.Amount = operation.Action switch
                    {
                        StakingAction.Stake => operation.Amount = updates
                            .Where(x => x.Type == StakingUpdateType.Stake || x.Type == StakingUpdateType.Restake)
                            .Sum(x => x.Amount),
                        StakingAction.Unstake => operation.Amount = updates
                            .Where(x => x.Type == StakingUpdateType.Unstake)
                            .Sum(x => x.Amount),
                        StakingAction.Finalize => operation.Amount = updates
                            .Where(x => x.Type == StakingUpdateType.Finalize)
                            .Sum(x => x.Amount),
                        _ => throw new NotImplementedException()
                    };
                    operation.BakerId = operation.Action == StakingAction.Finalize
                        ? updates.FirstOrDefault(x => x.Type == StakingUpdateType.Finalize)?.BakerId ?? staker.UnstakedBakerId ?? stakerBaker?.Id
                        : updates.FirstOrDefault(x => x.Type != StakingUpdateType.Finalize)?.BakerId ?? stakerBaker?.Id;
                    operation.StakingUpdatesCount = updates.Count;
                }
                else
                {
                    operation.Amount = 0;
                    operation.BakerId = operation.Action == StakingAction.Finalize
                        ? staker.UnstakedBakerId ?? stakerBaker?.Id
                        : stakerBaker?.Id;
                    operation.StakingUpdatesCount = 0;

                }

                if (Cache.Addresses.GetBaker(operation.BakerId) is L1Baker baker && baker != sender && baker != staker)
                {
                    Db.TryAttach(baker);
                    baker.StakingOpsCount++;
                }
            }
            #endregion

            Proto.Manager.Set(sender);
            Proto.Manager.Add(operation);
            Db.StakingOps.Add(operation);
            Context.StakingOps.Add(operation);
        }

        public async Task Revert(L1Block block, StakingOperation operation)
        {
            var sender = (await Cache.Addresses.GetAsync(operation.SenderId) as L1User)!;
            var staker = (await Cache.Addresses.GetAsync(operation.StakerId) as L1User)!;

            Db.TryAttach(sender);

            #region revert result
            if (operation.Status == OperationStatus.Applied)
            {
                if (Cache.Addresses.GetBaker(operation.BakerId) is L1Baker baker && baker != sender && baker != staker)
                {
                    Db.TryAttach(baker);
                    baker.StakingOpsCount--;
                }

                if (operation.StakingUpdatesCount != null)
                {
                    var updates = await Db.StakingUpdates
                        .Where(x => x.StakingOpId == operation.Id)
                        .OrderByDescending(x => x.Id)
                        .ToListAsync();
                    await new StakingUpdateCommit(Proto).Revert(updates);
                }
            }
            #endregion

            #region revert operation
            RevertPayFee(sender, operation.BakerFee);
            sender.Counter = operation.Counter - 1;
            sender.StakingOpsCount--;
            sender.Revealed = true;

            if (staker != sender)
            {
                Db.TryAttach(staker);
                staker.StakingOpsCount--;
            }

            Cache.Chain.Get().StakingOpsCount--;
            #endregion

            Db.StakingOps.Remove(operation);
            Cache.Chain.ReleaseManagerCounter();
            Cache.Chain.ReleaseOperationId();
        }

        async Task<List<StakingUpdate>> ParseStakingUpdates(L1Block block, StakingOperation operation, List<JsonElement> balanceUpdates)
        {
            var res = new List<StakingUpdate>();

            if (balanceUpdates.Count % 2 != 0)
                throw new Exception("Unexpected staking balance updates behavior");

            for (int i = 0; i < balanceUpdates.Count; i += 2)
            {
                var update = balanceUpdates[i];
                var kind = update.RequiredString("kind");
                var category = update.OptionalString("category");

                var nextUpdate = balanceUpdates[i + 1];
                var nextKind = nextUpdate.RequiredString("kind");
                var nextCategory = nextUpdate.OptionalString("category");

                if (kind == "contract")
                {
                    if (nextKind != "freezer" || nextCategory != "deposits")
                        throw new Exception("Unexpected staking balance updates behavior");

                    #region stake
                    var baker = nextUpdate.Required("staker").OptionalString("delegate") ?? GetFreezerBaker(nextUpdate);
                    var staker = nextUpdate.Required("staker").OptionalString("contract") ?? GetFreezerBaker(nextUpdate);
                    var change = nextUpdate.RequiredInt64("change");

                    if (staker != update.RequiredString("contract") || change != -update.RequiredInt64("change"))
                        throw new Exception("Unexpected staking balance updates behavior");

                    var pseudotokens = (BigInteger?)null;
                    if (i >= 2 && balanceUpdates[i - 1].RequiredString("kind") == "staking")
                    {
                        if (balanceUpdates[i - 2].RequiredString("kind") != "staking" ||
                            balanceUpdates[i - 2].RequiredString("change") != balanceUpdates[i - 1].RequiredString("change"))
                            throw new Exception("Unexpected staking balance updates behavior");

                        pseudotokens = balanceUpdates[i - 1].RequiredBigInteger("change");
                    }

                    res.Add(new StakingUpdate
                    {
                        Id = Cache.Chain.NextStakingUpdateId(),
                        ChainId = block.ChainId,
                        Level = block.Level,
                        Timestamp = block.Timestamp,
                        Cycle = block.Cycle,
                        BakerId = Cache.Addresses.GetExistingBaker(baker).Id,
                        StakerId = (await Cache.Addresses.GetExistingAsync(staker)).Id,
                        Type = StakingUpdateType.Stake,
                        Amount = change,
                        Pseudotokens = pseudotokens,
                        StakingOpId = operation.Id,
                    });
                    #endregion
                }
                else if (kind == "freezer" && category == "deposits")
                {
                    if (nextKind == "freezer" && nextCategory == "unstaked_deposits")
                    {
                        #region unstake
                        var baker = nextUpdate.Required("staker").RequiredString("delegate");
                        var staker = nextUpdate.Required("staker").RequiredString("contract");
                        var change = nextUpdate.RequiredInt64("change");
                        var cycle = nextUpdate.RequiredInt32("cycle");

                        if (baker != (update.Required("staker").OptionalString("delegate") ?? GetFreezerBaker(update)) ||
                            staker != (update.Required("staker").OptionalString("contract") ?? GetFreezerBaker(update)) ||
                            change != -update.RequiredInt64("change"))
                            throw new Exception("Unexpected staking balance updates behavior");

                        var pseudotokens = (BigInteger?)null;
                        if (i >= 2 && balanceUpdates[i - 1].RequiredString("kind") == "staking")
                        {
                            if (balanceUpdates[i - 2].RequiredString("kind") != "staking" ||
                                balanceUpdates[i - 2].RequiredString("change") != balanceUpdates[i - 1].RequiredString("change"))
                                throw new Exception("Unexpected staking balance updates behavior");

                            pseudotokens = -balanceUpdates[i - 1].RequiredBigInteger("change");
                        }

                        res.Add(new StakingUpdate
                        {
                            Id = Cache.Chain.NextStakingUpdateId(),
                            ChainId = block.ChainId,
                            Level = block.Level,
                            Timestamp = block.Timestamp,
                            Cycle = cycle,
                            BakerId = Cache.Addresses.GetExistingBaker(baker).Id,
                            StakerId = (await Cache.Addresses.GetExistingAsync(staker)).Id,
                            Type = StakingUpdateType.Unstake,
                            Amount = change,
                            Pseudotokens = pseudotokens,
                            StakingOpId = operation.Id,
                        });
                        #endregion
                    }
                    else
                    {
                        throw new Exception("Unexpected staking balance updates behavior");
                    }
                }
                else if (kind == "freezer" && category == "unstaked_deposits")
                {
                    if (nextKind == "contract")
                    {
                        #region finalize
                        var baker = update.Required("staker").RequiredString("delegate");
                        var staker = update.Required("staker").RequiredString("contract");
                        var change = nextUpdate.RequiredInt64("change");
                        var cycle = update.RequiredInt32("cycle");

                        if (staker != nextUpdate.RequiredString("contract") || change != -update.RequiredInt64("change"))
                            throw new Exception("Unexpected staking balance updates behavior");

                        res.Add(new StakingUpdate
                        {
                            Id = Cache.Chain.NextStakingUpdateId(),
                            ChainId = block.ChainId,
                            Level = block.Level,
                            Timestamp = block.Timestamp,
                            Cycle = cycle,
                            BakerId = Cache.Addresses.GetExistingBaker(baker).Id,
                            StakerId = (await Cache.Addresses.GetExistingAsync(staker)).Id,
                            Type = StakingUpdateType.Finalize,
                            Amount = change,
                            Pseudotokens = null,
                            StakingOpId = operation.Id,
                        });
                        #endregion
                    }
                    else if (nextKind == "freezer" && nextCategory == "deposits")
                    {
                        #region restake
                        var baker = nextUpdate.Required("staker").OptionalString("delegate") ?? GetFreezerBaker(nextUpdate);
                        var staker = nextUpdate.Required("staker").OptionalString("contract") ?? GetFreezerBaker(nextUpdate);
                        var change = nextUpdate.RequiredInt64("change");
                        var cycle = update.RequiredInt32("cycle");

                        if (baker != (update.Required("staker").OptionalString("delegate") ?? GetFreezerBaker(update)) ||
                            staker != (update.Required("staker").OptionalString("contract") ?? GetFreezerBaker(update)) ||
                            change != -update.RequiredInt64("change"))
                            throw new Exception("Unexpected staking balance updates behavior");

                        var pseudotokens = (BigInteger?)null;
                        if (i >= 2 && balanceUpdates[i - 1].RequiredString("kind") == "staking")
                        {
                            if (balanceUpdates[i - 2].RequiredString("kind") != "staking" ||
                                balanceUpdates[i - 2].RequiredString("change") != balanceUpdates[i - 1].RequiredString("change"))
                                throw new Exception("Unexpected staking balance updates behavior");

                            pseudotokens = balanceUpdates[i - 1].RequiredBigInteger("change");
                        }

                        res.Add(new StakingUpdate
                        {
                            Id = Cache.Chain.NextStakingUpdateId(),
                            ChainId = block.ChainId,
                            Level = block.Level,
                            Timestamp = block.Timestamp,
                            Cycle = cycle,
                            BakerId = Cache.Addresses.GetExistingBaker(baker).Id,
                            StakerId = (await Cache.Addresses.GetExistingAsync(staker)).Id,
                            Type = StakingUpdateType.Restake,
                            Amount = change,
                            Pseudotokens = pseudotokens,
                            StakingOpId = operation.Id,
                        });
                        #endregion
                    }
                    else
                    {
                        throw new Exception("Unexpected staking balance updates behavior");
                    }
                }
                else if (kind == "staking" && nextKind == "staking")
                {
                    if (balanceUpdates.Count == 2)
                    {
                        #region burn pseudotokens
                        if (operation.Action != StakingAction.Unstake ||
                            category != "delegate_denominator" ||
                            nextCategory != "delegator_numerator" ||
                            update.RequiredString("change") != nextUpdate.RequiredString("change"))
                            throw new Exception("Unexpected staking balance updates behavior");

                        var pseudotokens = -update.RequiredBigInteger("change");
                        if (pseudotokens < BigInteger.Zero)
                            throw new Exception("Unexpected staking balance updates behavior");

                        if (pseudotokens > BigInteger.Zero)
                        {
                            res.Add(new StakingUpdate
                            {
                                Id = Cache.Chain.NextStakingUpdateId(),
                                ChainId = block.ChainId,
                                Level = block.Level,
                                Timestamp = block.Timestamp,
                                Cycle = block.Cycle,
                                BakerId = Cache.Addresses.GetExistingBaker(update.RequiredString("delegate")).Id,
                                StakerId = (await Cache.Addresses.GetExistingAsync(nextUpdate.RequiredString("delegator"))).Id,
                                Type = StakingUpdateType.BurnPseudotokens,
                                Amount = 0,
                                Pseudotokens = pseudotokens,
                                StakingOpId = operation.Id,
                            });
                        }
                        #endregion
                    }
                    else if (i + 2 >= balanceUpdates.Count || !ConsumesPseudotokens(balanceUpdates[i + 2], balanceUpdates[i + 3]))
                    {
                        throw new Exception("Unexpected staking balance updates behavior");
                    }
                }
                else
                {
                    throw new Exception("Unexpected staking balance updates behavior");
                }
            }

            return res;
        }

        static bool ConsumesPseudotokens(JsonElement update, JsonElement nextUpdate)
        {
            var kind = update.RequiredString("kind");
            var category = update.OptionalString("category");

            return kind == "contract"
                || (kind == "freezer" && category == "deposits")
                || (kind == "freezer" && category == "unstaked_deposits"
                    && nextUpdate.RequiredString("kind") == "freezer"
                    && nextUpdate.OptionalString("category") == "deposits");
        }

        protected virtual string GetFreezerBaker(JsonElement update)
        {
            return update.Required("staker").RequiredString("baker");
        }
    }
}
