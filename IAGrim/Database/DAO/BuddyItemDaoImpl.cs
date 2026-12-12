
using IAGrim.Database.DAO.Table;
using IAGrim.Database.Dto;
using IAGrim.Database.Interfaces;
using IAGrim.Utilities;
using log4net;
using NHibernate;
using NHibernate.Transform;
using EvilsoftCommons;
using IAGrim.Backup.Cloud.Dto;
using IAGrim.Database.DAO;
using IAGrim.Database.DAO.Dto;
using IAGrim.Database.DAO.Util;
using IAGrim.Services.Dto;
using NHibernate.Criterion;

namespace IAGrim.Database {
    public class BuddyItemDaoImpl : BaseDao<BuddyItem>, IBuddyItemDao {
        private static readonly ILog Logger = LogManager.GetLogger(typeof(BuddyItemDaoImpl));
        private readonly IDatabaseItemStatDao _databaseItemStatDao;

        public BuddyItemDaoImpl(SessionFactory sessionCreator, IDatabaseItemStatDao databaseItemStatDao) : base(sessionCreator) {
            _databaseItemStatDao = databaseItemStatDao;
        }

        public void RemoveBuddy(long buddyId) {
            using (ISession session = SessionCreator.OpenSession()) {
                using (ITransaction transaction = session.BeginTransaction()) {
                    session.CreateSQLQuery($"DELETE FROM {BuddyItemsTable.Table} WHERE {BuddyItemsTable.SubscriptionId} = :id")
                        .SetParameter("id", buddyId)
                        .ExecuteUpdate();

                    session.CreateSQLQuery($"DELETE FROM {BuddySubscriptionTable.Table} WHERE {BuddySubscriptionTable.Id} = :id")
                        .SetParameter("id", buddyId)
                        .ExecuteUpdate();

                    // Remove record from records table (lookup table)
                    session.CreateSQLQuery($"DELETE FROM {BuddyItemRecordTable.Table} WHERE NOT {BuddyItemRecordTable.Item} IN (SELECT {BuddyItemsTable.RemoteItemId} FROM {BuddyItemsTable.Table})")
                        .ExecuteUpdate();


                    // Replica stats
                    session.CreateSQLQuery($"DELETE FROM ReplicaItemRow WHERE replicaitemid IN (SELECT id FROM ReplicaItem2 WHERE playeritemid IS NULL AND NOT buddyitemid IN (SELECT {BuddyItemsTable.RemoteItemId} FROM {BuddyItemsTable.Table}))")
                        .ExecuteUpdate();

                    session.CreateSQLQuery($"DELETE FROM ReplicaItem2 WHERE playeritemid IS NULL AND NOT buddyitemid IN (SELECT {BuddyItemsTable.RemoteItemId} FROM {BuddyItemsTable.Table})")
                        .ExecuteUpdate();

                    transaction.Commit();
                }
            }
        }

        public long GetNumItems(long subscriptionId) {
            using (ISession session = SessionCreator.OpenSession()) {
                var numItems = session
                    .CreateSQLQuery(
                        $"SELECT COUNT(*) FROM {BuddyItemsTable.Table} WHERE {BuddyItemsTable.SubscriptionId} = :id")
                    .SetParameter("id", subscriptionId)
                    .UniqueResult<long>();

                return numItems;
            }
        }

        public IList<string> GetOnlineIds(BuddySubscription subscription) {
            using (ISession session = SessionCreator.OpenSession()) {
                return session.CreateCriteria<BuddyItem>()
                    .Add(Restrictions.Eq(nameof(BuddyItem.BuddyId), subscription.Id))
                    .SetProjection(Projections.Property(nameof(BuddyItem.RemoteItemId)))
                    .List<string>();
            }
        }

        public void Save(BuddySubscription subscription, List<BuddyItem> items) {
            using (ISession session = SessionCreator.OpenSession()) {
                using (ITransaction transaction = session.BeginTransaction()) {
                    foreach (var item in items) {
                        item.BuddyId = subscription.Id;
                        session.Save(item);
                    }


                    // Update / Insert records into lookup table
                    foreach (var item in items) {
                        foreach (var record in new[] {item.BaseRecord, item.PrefixRecord, item.SuffixRecord, item.MateriaRecord}) {
                            if (!string.IsNullOrEmpty(record)) {
                                session.CreateSQLQuery(
                                        $@"INSERT OR IGNORE INTO {BuddyItemRecordTable.Table} ({BuddyItemRecordTable.Item}, {BuddyItemRecordTable.Record}) 
                                                VALUES (:id, :record)")
                                    .SetParameter("id", item.RemoteItemId)
                                    .SetParameter("record", record)
                                    .ExecuteUpdate();
                            }
                        }
                    }

                    transaction.Commit();
                }

                UpdatePetRecords(session, items);
            }
        }


        public void UpdatePetRecords(ISession session, List<BuddyItem> items) {
            using (ITransaction transaction = session.BeginTransaction()) {
                // Now that we have base stats, we can calculate pet records as well
                var stats = _databaseItemStatDao.GetStats(session, StatFetch.BuddyItems);
                for (int i = 0; i < items.Count; i++) {
                    UpdatePetRecords(session, items.ElementAt(i), stats);
                }
                transaction.Commit();
            }
        }


        private void UpdatePetRecords(ISession session, BuddyItem item, Dictionary<string, List<DBStatRow>> stats) {
            var records = PlayerItemDaoImpl.GetRecordsForItem(item);

            var table = BuddyItemRecordTable.Table;
            var id = BuddyItemRecordTable.Item;
            var rec = BuddyItemRecordTable.Record;
            foreach (var record in PlayerItemDaoImpl.GetPetBonusRecords(stats, records)) {
                Logger.Debug($"INSERT OR IGNORE INTO {table} ({id}, {rec}) VALUES ({item.RemoteItemId}, {record})");
                session.CreateSQLQuery($"INSERT OR IGNORE INTO {table} ({id}, {rec}) VALUES (:id, :record)")
                    .SetParameter("id", item.RemoteItemId)
                    .SetParameter("record", record)
                    .ExecuteUpdate();
            }
        }

        public void Delete(BuddySubscription subscription, List<DeleteItemDto> items) {
            using (ISession session = SessionCreator.OpenSession()) {
                using (ITransaction transaction = session.BeginTransaction()) {
                    foreach (var item in items) {
                        session.CreateSQLQuery($@"DELETE FROM {BuddyItemsTable.Table} 
                                WHERE {BuddyItemsTable.RemoteItemId} = :cloudId
                                AND {BuddyItemsTable.SubscriptionId} = :subscriptionId")
                            .SetParameter("cloudId", item.Id)
                            .SetParameter("subscriptionId", subscription.Id)
                            .ExecuteUpdate();
                    }

                    // Remove record from records table (lookup table)
                    session.CreateSQLQuery($"DELETE FROM {BuddyItemRecordTable.Table} WHERE NOT {BuddyItemRecordTable.Item} IN (SELECT {BuddyItemsTable.RemoteItemId} FROM {BuddyItemsTable.Table})")
                        .ExecuteUpdate();

                    session.CreateSQLQuery($"DELETE FROM ReplicaItemRow WHERE replicaitemid IN (SELECT id FROM ReplicaItem2 WHERE playeritemid IS NULL AND NOT buddyitemid IN (SELECT {BuddyItemsTable.RemoteItemId} FROM {BuddyItemsTable.Table}))")
                        .ExecuteUpdate();

                    session.CreateSQLQuery($"DELETE FROM ReplicaItem2 WHERE playeritemid IS NULL AND NOT buddyitemid IN (SELECT {BuddyItemsTable.RemoteItemId} FROM {BuddyItemsTable.Table})")
                        .ExecuteUpdate();

                    transaction.Commit();
                }
            }
        }

        public IList<BuddyItem> ListMissingReplica() {
            // TODO: Relics are "ItemArtifact", those will crash the game.
            var specificItemTypesOnlySql = $@"
                
                    select baserecord from databaseitem_V2 db where db.baserecord in (
						select baserecord from buddyitems_v6
					)
                    AND exists (
                        select id_databaseitem from databaseitemstat_v2 dbs 
                        WHERE stat = 'Class' 
                        AND TextValue in ( 
                            'ArmorProtective_Head', 
                            'ArmorProtective_Hands', 
                            'ArmorProtective_Feet', 
                            'ArmorProtective_Legs', 
                            'ArmorProtective_Chest', 
                            'ArmorProtective_Waist', 
                            'ArmorJewelry_Medal', 
                            'ArmorJewelry_Ring', 
                            'ArmorProtective_Shoulders', 
                            'ArmorJewelry_Amulet',
                            'WeaponMelee_Dagger', 
                            'WeaponMelee_Mace', 
                            'WeaponMelee_Axe',
                            'WeaponMelee_Spear2h',
                            'WeaponMelee_Scepter',
                            'WeaponMelee_Sword',
                            'WeaponMelee_Sword2h',
                            'WeaponMelee_Mace2h',
                            'WeaponMelee_Axe2h',
                            'WeaponHunting_Ranged1h',
                            'WeaponHunting_Ranged2h',
                            'WeaponArmor_Offhand',
                            'WeaponArmor_Shield',
                            'ItemArtifact'
                        ) 
                        AND db.id_databaseitem = dbs.id_databaseitem
                    )
                ";


            var sql = $@"SELECT

                                BI.{BuddyItemsTable.BaseRecord} as BaseRecord,
                                BI.{BuddyItemsTable.PrefixRecord} as PrefixRecord,
                                BI.{BuddyItemsTable.SuffixRecord} as SuffixRecord,
                                BI.{BuddyItemsTable.ModifierRecord} as ModifierRecord,
                                BI.{BuddyItemsTable.TransmuteRecord} as TransmuteRecord,
                                BI.{BuddyItemsTable.MateriaRecord} as MateriaRecord,
                                BI.AscendantAffixNameRecord as AscendantAffixNameRecord,
                                BI.AscendantAffix2hNameRecord as AscendantAffix2hNameRecord,
                                BI.{BuddyItemsTable.Rarity} as Rarity,
                                BI.{BuddyItemsTable.PrefixRarity} as PrefixRarity,
                                BI.{BuddyItemsTable.Name} as name,
                                BI.{BuddyItemsTable.Seed} as Seed,
                                BI.{BuddyItemsTable.RelicSeed} as RelicSeed,
                                BI.{BuddyItemsTable.EnchantmentSeed} as EnchantmentSeed,
 
                                BI.{BuddyItemsTable.LevelRequirement} as MinimumLevel,
                                BI.{BuddyItemsTable.RemoteItemId} as RemoteItemId,
                                BI.{BuddyItemsTable.StackCount} as Count,
                                BI.{BuddyItemsTable.SubscriptionId} as BuddyId,
                                BI.{BuddyItemsTable.IsHardcore} as IsHardcore,
                                BI.RerollsUsed as RerollsUsed,
                                BI.AffixRerollsUsed as AffixRerollsUsed,
                                S.{BuddySubscriptionTable.Nickname} as Stash


                FROM {BuddyItemsTable.Table} BI, {BuddySubscriptionTable.Table} S
                WHERE BI.{BuddyItemsTable.RemoteItemId} NOT IN (SELECT R.BuddyItemId FROM ReplicaItem2 R)

                AND BI.{BuddyItemsTable.BaseRecord} IN ({specificItemTypesOnlySql})
                AND {BuddyItemsTable.SubscriptionId} = {BuddySubscriptionTable.Id}

                order by RANDOM ()
                ";

            using (ISession session = SessionCreator.OpenSession()) {
                Logger.Debug(string.Join(" ", sql));
                var q = session.CreateSQLQuery(string.Join(" ", sql));
                q.AddScalar("BaseRecord", NHibernateUtil.String);
                q.AddScalar("PrefixRecord", NHibernateUtil.String);
                q.AddScalar("SuffixRecord", NHibernateUtil.String);
                q.AddScalar("ModifierRecord", NHibernateUtil.String);
                q.AddScalar("TransmuteRecord", NHibernateUtil.String);
                q.AddScalar("MateriaRecord", NHibernateUtil.String);
                q.AddScalar("AscendantAffixNameRecord", NHibernateUtil.String);
                q.AddScalar("AscendantAffix2hNameRecord", NHibernateUtil.String);
                q.AddScalar("Rarity", NHibernateUtil.String);
                q.AddScalar("PrefixRarity", NHibernateUtil.Int64);
                q.AddScalar("name", NHibernateUtil.String);
                q.AddScalar("Seed", NHibernateUtil.Int64);
                q.AddScalar("RelicSeed", NHibernateUtil.Int64);
                q.AddScalar("EnchantmentSeed", NHibernateUtil.Int64);
                q.AddScalar("MinimumLevel", NHibernateUtil.UInt32);
                q.AddScalar("RemoteItemId", NHibernateUtil.String);
                q.AddScalar("Count", NHibernateUtil.UInt32);
                q.AddScalar("BuddyId", NHibernateUtil.Int64);
                q.AddScalar("IsHardcore", NHibernateUtil.Boolean);
                q.AddScalar("RerollsUsed", NHibernateUtil.Int64);
                q.AddScalar("AffixRerollsUsed", NHibernateUtil.Int64);
                q.AddScalar("Stash", NHibernateUtil.String);



                Logger.Debug(q.QueryString);
                q.SetResultTransformer(Transformers.AliasToBean<BuddyItem>());
                var result = q.List<BuddyItem>();

                return result;
            }

        }


        /// <summary>
        /// Fill in name, rarity, level requirement and prefix rarity from the local Grim Dawn database.
        /// The buddy sync only carries records and seeds, so these are derived here exactly the way they are
        /// for the user's own items. Deriving them locally also keeps a buddy's items filterable by level and
        /// rarity, and searchable by name, for whichever language and game version this client is running.
        /// </summary>
        public void UpdateItemDetails(IList<BuddyItem> items) {
            if (items.Count == 0) {
                return;
            }

            Logger.Debug($"Updating name, rarity and level requirement for {items.Count} buddy items");

            string updateSql = $@"UPDATE {BuddyItemsTable.Table} SET 
                    {BuddyItemsTable.Name} = :name,
                    {BuddyItemsTable.NameLowercase} = :nameLowercase,
                    {BuddyItemsTable.Rarity} = :rarity,
                    {BuddyItemsTable.PrefixRarity} = :prefixRarity,
                    {BuddyItemsTable.LevelRequirement} = :levelRequirement
                    WHERE {BuddyItemsTable.RemoteItemId} = :id";

            using (ISession session = SessionCreator.OpenSession()) {
                var stats = _databaseItemStatDao.GetStats(session, StatFetch.BuddyItems);
                var itemTags = PlayerItemDaoImpl.LoadItemTags(session);

                using (ITransaction transaction = session.BeginTransaction()) {
                    foreach (var item in items) {
                        // A record this database has never seen (a mod the user doesn't have, or a newer game
                        // version) would resolve to a blank name and "Unknown" rarity. Leave the item as it is
                        // and pick it up again once the database does know the record.
                        if (string.IsNullOrEmpty(item.BaseRecord) || !stats.ContainsKey(item.BaseRecord)) {
                            continue;
                        }

                        var records = PlayerItemDaoImpl.GetRecordsForItem(item);
                        var name = ItemOperationsUtility.GetItemName(itemTags, stats, item);

                        session.CreateSQLQuery(updateSql)
                            .SetParameter("id", item.RemoteItemId)
                            .SetParameter("name", name)
                            .SetParameter("nameLowercase", name.ToLowerInvariant())
                            .SetParameter("rarity", ItemOperationsUtility.GetRarityForRecords(stats, records))
                            .SetParameter("prefixRarity", PlayerItemDaoImpl.GetGreenQualityLevelForRecords(stats, records))
                            .SetParameter("levelRequirement", (double) ItemOperationsUtility.GetMinimumLevelForRecords(stats, records))
                            .ExecuteUpdate();
                    }

                    transaction.Commit();
                }
            }

            Logger.Debug("Item details updated");
        }

        /// <summary>
        /// Transformers.AliasToBean<BuddyItem>() has simply been too unreliable
        /// </summary>
        /// <param name="o"></param>
        /// <returns></returns>
        private BuddyItem ToDomainObject(object ob) {
            object[] obj = (object[]) ob;
            var count = (long) obj[10];
            // levelrequirement is a REAL column, so SQLite hands back a boxed double.
            var minimumLevel = obj[8] != null ? Convert.ToSingle(obj[8]) : 0f;

            var id = (string) obj[9];
            return new BuddyItem {
                BaseRecord = obj[0] as string,
                PrefixRecord = obj[1] as string,
                SuffixRecord = obj[2] as string,
                ModifierRecord = obj[3] as string,
                TransmuteRecord = obj[4] as string,
                MateriaRecord = obj[5] as string,
                Rarity = obj[6] as string,
                Name = obj[7] as string,
                MinimumLevel = minimumLevel,
                Stash = obj[11] as string,
                RemoteItemId = id,
                Count = (uint) count
            };
        }

        public IList<BuddyItem> ListAll(string where) {
            if (string.IsNullOrEmpty(where))
                where = "WHERE 1=1";
            var sql = $@"SELECT {BuddyItemsTable.BaseRecord} as BaseRecord,
                                {BuddyItemsTable.PrefixRecord} as PrefixRecord,
                                {BuddyItemsTable.SuffixRecord} as SuffixRecord,
                                {BuddyItemsTable.ModifierRecord} as ModifierRecord,
                                {BuddyItemsTable.TransmuteRecord} as TransmuteRecord,
                                {BuddyItemsTable.MateriaRecord} as MateriaRecord,
                                {BuddyItemsTable.Rarity} as Rarity,
                                {BuddyItemsTable.Name} as Name,
                                {BuddyItemsTable.LevelRequirement} as MinimumLevel,
                                {BuddyItemsTable.RemoteItemId} as RemoteItemId,
                                MAX(1, {BuddyItemsTable.StackCount}) as Count,
                                {BuddySubscriptionTable.Nickname} as Buddy
                        FROM {BuddyItemsTable.Table}, {BuddySubscriptionTable.Table}
                        {where}
                        AND {BuddyItemsTable.SubscriptionId} = {BuddySubscriptionTable.Id}
            ";


            using (ISession session = SessionCreator.OpenSession()) {
                return session.CreateSQLQuery(sql)
                    .List<object>()
                    .Select(ToDomainObject)
                    .ToList();
            }
        }

        /// <summary>
        /// Items whose name, rarity and level requirement have not been resolved against the local database yet.
        /// Rarity is always written once an item has been processed, so a processed item drops out of this list.
        /// </summary>
        public IList<BuddyItem> ListItemsWithMissingDetails() {
            // Parenthesised: ListAll() appends the subscription join with AND, which binds tighter than OR.
            return ListAll($"WHERE ({BuddyItemsTable.Name} IS NULL OR {BuddyItemsTable.Rarity} IS NULL OR {BuddyItemsTable.Rarity} = '')");
        }

        public override IList<BuddyItem> ListAll() {
            return ListAll(string.Empty);
        }

        class DatabaseItemStatQuery {
            public required string SQL;
            public required Dictionary<string, string[]> Parameters;
        }

        private static DatabaseItemStatQuery? CreateDatabaseStatQueryParams(ItemSearchRequest query) {
            List<string> queryFragments = new List<string>();
            Dictionary<string, string[]> queryParamsList = new Dictionary<string, string[]>();

            // Add the damage/resist filter
            foreach (string[] filter in query.Filters) {
                queryFragments.Add(
                    $@"EXISTS (SELECT {DatabaseItemStatTable.Item} FROM {DatabaseItemStatTable.Table} dbs 
                    WHERE {DatabaseItemStatTable.Stat} in ( :filter_{filter.GetHashCode()} ) 
                    AND db.{DatabaseItemTable.Id} = dbs.{DatabaseItemStatTable.Item})"
                );
                queryParamsList.Add($"filter_{filter.GetHashCode()}", filter);
            }


            if (query.IsRetaliation) {
                queryFragments.Add(
                    $@"EXISTS (SELECT {DatabaseItemStatTable.Item} FROM {DatabaseItemStatTable.Table} dbs
                    WHERE {DatabaseItemStatTable.Stat} LIKE 'retaliation%' 
                    AND db.{DatabaseItemTable.Id} = dbs.{DatabaseItemStatTable.Item})");
            }

            foreach (var desiredClass in query.Classes) {
                queryFragments.Add(
                    $@"EXISTS (SELECT {DatabaseItemStatTable.Item} FROM {DatabaseItemStatTable.Table} dbs 
                        WHERE {DatabaseItemStatTable.Stat} IN ('augmentSkill1Extras','augmentSkill2Extras','augmentMastery1','augmentMastery2') 
                        AND {DatabaseItemStatTable.TextValue} = '{desiredClass}'" // Not ideal
                    + $" AND db.{DatabaseItemTable.Id} = dbs.{DatabaseItemStatTable.Item})"
                );
            }


            // Can be several slots for stuff like "2 Handed"
            if (query.Slot?.Length > 0) {
                queryFragments.Add($@"
                    EXISTS (SELECT {DatabaseItemStatTable.Item} FROM {DatabaseItemStatTable.Table} dbs 
                    WHERE {DatabaseItemStatTable.Stat} = 'Class' 
                    AND {DatabaseItemStatTable.TextValue} IN ( :class ) 
                    AND db.{DatabaseItemTable.Id} = dbs.{DatabaseItemStatTable.Item})"
                );
                queryParamsList.Add("class", query.Slot);
            }

            // Only items which grants new skills
            if (query.WithGrantSkillsOnly) {
                // TODO: Are there any prefixes or suffixes which grants skills?
                queryFragments.Add($"{BuddyItemsTable.BaseRecord} IN ({ItemSkillDaoImpl.OwnedSkillGrantingRecordsQuery})");
            }

            if (query.WithSummonerSkillOnly) {
                queryFragments.Add($@"{BuddyItemsTable.BaseRecord} IN (SELECT p.baserecord as PlayerItemRecord
                    from itemskill_v2 s, itemskill_mapping map, DatabaseItem_v2 db,  playeritem p, DatabaseItemStat_v2 stat  
                    where s.id_skill = map.id_skill 
                    and map.id_databaseitem = db.id_databaseitem  
                    and db.baserecord = p.baserecord 
                    and stat.id_databaseitem = s.id_databaseitem
                    and stat.stat = 'spawnObjects')");
            }

            if (queryFragments.Count > 0) {
                string sql = $"SELECT {BuddyItemRecordTable.Item} FROM {BuddyItemRecordTable.Table} WHERE {BuddyItemRecordTable.Record} IN (";
                sql += $@"select {DatabaseItemTable.Record} FROM {DatabaseItemTable.Table} db 
                        WHERE db.{DatabaseItemTable.Record} IN (
                                      SELECT {BuddyItemsTable.BaseRecord} FROM {BuddyItemsTable.Table}
                                UNION SELECT {BuddyItemsTable.PrefixRecord} FROM {BuddyItemsTable.Table} 
                                UNION SELECT {BuddyItemsTable.SuffixRecord} FROM {BuddyItemsTable.Table} 
                                UNION SELECT {BuddyItemsTable.MateriaRecord} FROM {BuddyItemsTable.Table}
                        ) ";
                sql += " AND " + string.Join(" AND ", queryFragments);
                sql += ")";
                return new DatabaseItemStatQuery {
                    SQL = sql,
                    Parameters = queryParamsList
                };
            }

            return null;
        }

        public IList<BuddyItem> FindBy(ItemSearchRequest query) {
            List<string> queryFragments = new List<string>();
            Dictionary<string, object> queryParams = new Dictionary<string, object>();

            if (!string.IsNullOrEmpty(query.Wildcard)) {
                queryFragments.Add($"(BI.{BuddyItemsTable.NameLowercase} LIKE :name OR R.id IN (SELECT replicaitemid FROM replicaitemrow WHERE IFNULL(textlowercase, text) LIKE :wildcard))");
                queryParams.Add("wildcard", $"%{query.Wildcard.ToLower()}%");
                queryParams.Add("name", $"%{query.Wildcard.Replace(' ', '%').ToLowerInvariant()}%");
            }


            queryFragments.Add($"(LOWER(BI.{BuddyItemsTable.Mod}) = LOWER( :mod ) OR BI.{BuddyItemsTable.Mod} IS NULL)");
            queryParams.Add("mod", query.Mod ?? string.Empty);

            if (!string.IsNullOrEmpty(query.Rarity)) {
                queryFragments.Add($"BI.{BuddyItemsTable.Rarity} = :rarity");
                queryParams.Add("rarity", query.Rarity);
            }
            
            if (query.PrefixRarity > 1) {
                queryFragments.Add($"BI.{BuddyItemsTable.PrefixRarity} >= :prefixRarity");
                queryParams.Add("prefixRarity", query.PrefixRarity);
            }

            queryFragments.Add(query.IsHardcore ? "BI.IsHardcore" : "NOT BI.IsHardcore");

            if (query.HasAscendant) {
                queryFragments.Add("(TRIM(IFNULL(BI.AscendantAffixNameRecord, '')) != '' OR TRIM(IFNULL(BI.AscendantAffix2hNameRecord, '')) != '')");
            }

            if (query.RecentOnly) {
                queryFragments.Add($"BI.{BuddyItemsTable.CreatedAt} > :filter_recentOnly");
                queryParams.Add("filter_recentOnly", DateTime.UtcNow.AddHours(-12).ToTimestamp());
            }

            // Add the MINIMUM level requirement (if any)
            if (query.MinimumLevel > 0) {
                queryFragments.Add($"BI.{BuddyItemsTable.LevelRequirement} >= :minlevel");
                queryParams.Add("minlevel", query.MinimumLevel);
            }

            // Add the MAXIMUM level requirement (if any)
            if (query.MaximumLevel < 120 && query.MaximumLevel > 0) {
                queryFragments.Add($"BI.{BuddyItemsTable.LevelRequirement} <= :maxlevel");
                queryParams.Add("maxlevel", query.MaximumLevel);
            }

            queryFragments.Add($"NOT S.{BuddySubscriptionTable.IsHidden}");

            List<string> sql = new List<string>();
            sql.Add($@"SELECT
                                BI.{BuddyItemsTable.BaseRecord} as BaseRecord,
                                BI.{BuddyItemsTable.PrefixRecord} as PrefixRecord,
                                BI.{BuddyItemsTable.SuffixRecord} as SuffixRecord,
                                BI.{BuddyItemsTable.ModifierRecord} as ModifierRecord,
                                BI.{BuddyItemsTable.TransmuteRecord} as TransmuteRecord,
                                BI.{BuddyItemsTable.MateriaRecord} as MateriaRecord,
                                BI.{BuddyItemsTable.Rarity} as Rarity,
                                BI.{BuddyItemsTable.PrefixRarity} as PrefixRarity,
                                BI.{BuddyItemsTable.Name} as Name,
 
                                BI.{BuddyItemsTable.LevelRequirement} as MinimumLevel,
                                BI.{BuddyItemsTable.RemoteItemId} as RemoteItemId,
                                BI.{BuddyItemsTable.StackCount} as Count,
                                BI.{BuddyItemsTable.SubscriptionId} as BuddyId,
                                S.{BuddySubscriptionTable.Nickname} as Stash,
                                coalesce((SELECT group_concat(Record, '|') FROM {BuddyItemRecordTable.Table} pir WHERE pir.{BuddyItemRecordTable.Item} = BI.{BuddyItemsTable.RemoteItemId} AND NOT {BuddyItemRecordTable.Record} IN (BI.BaseRecord, BI.SuffixRecord, BI.MateriaRecord, BI.PrefixRecord)), '') AS PetRecord,
                                IFNULL((select json_group_array(json_object('text', text, 'type', type)) from ReplicaItemRow where replicaitemid = R.id), '[]') AS ReplicaInfo
                FROM {BuddyItemsTable.Table} BI, {BuddySubscriptionTable.Table} S 
                LEFT OUTER JOIN ReplicaItem2 R ON BI.{BuddyItemsTable.RemoteItemId} = R.buddyitemid
                WHERE "
                    + string.Join(" AND ", queryFragments)
                    + $" AND BI.{BuddyItemsTable.SubscriptionId} = S.{BuddySubscriptionTable.Id} "
            );

            var subquery = CreateDatabaseStatQueryParams(query);
            if (subquery != null) {
                sql.Add($" AND BI.{BuddyItemsTable.RemoteItemId} IN ({subquery.SQL})");
            }



            using (ISession session = SessionCreator.OpenSession()) {
                Logger.Debug(string.Join(" ", sql));
                var q = session.CreateSQLQuery(string.Join(" ", sql));
                q.AddScalar("BaseRecord", NHibernateUtil.String);
                q.AddScalar("PrefixRecord", NHibernateUtil.String);
                q.AddScalar("SuffixRecord", NHibernateUtil.String);
                q.AddScalar("ModifierRecord", NHibernateUtil.String);
                q.AddScalar("TransmuteRecord", NHibernateUtil.String);
                q.AddScalar("MateriaRecord", NHibernateUtil.String);
                q.AddScalar("Rarity", NHibernateUtil.String);
                q.AddScalar("PrefixRarity", NHibernateUtil.Int64);
                q.AddScalar("Name", NHibernateUtil.String);
                
                q.AddScalar("MinimumLevel", NHibernateUtil.UInt32);
                q.AddScalar("RemoteItemId", NHibernateUtil.String);
                q.AddScalar("Count", NHibernateUtil.UInt32);
                q.AddScalar("BuddyId", NHibernateUtil.Int64);
                q.AddScalar("Stash", NHibernateUtil.String);
                q.AddScalar("PetRecord", NHibernateUtil.String);
                q.AddScalar("ReplicaInfo", NHibernateUtil.String);

                foreach (var key in queryParams.Keys) {
                    q.SetParameter(key, queryParams[key]);
                    Logger.Debug($"{key}: " + queryParams[key]);
                }

                if (subquery != null) {
                    foreach (var key in subquery.Parameters.Keys) {
                        q.SetParameterList(key, subquery.Parameters[key]);
                        Logger.Debug($"{key}: " + string.Join(",", subquery.Parameters[key]));
                    }
                }

                Logger.Debug(q.QueryString);
                q.SetResultTransformer(Transformers.AliasToBean<BuddyItem>());
                var result = q.List<BuddyItem>();

                
                Logger.Debug($"Search returned {result.Count} items");
                return result;
            }
        }

        public void Delete() {
            using (ISession session = SessionCreator.OpenSession()) {
                using (ITransaction transaction = session.BeginTransaction()) {
                    session.CreateSQLQuery($"DELETE FROM {BuddyItemsTable.Table} WHERE {BuddyItemsTable.SubscriptionId}")
                        .ExecuteUpdate();

                    session.CreateSQLQuery($"DELETE FROM {BuddySubscriptionTable.Table} WHERE {BuddySubscriptionTable.Id}")
                        .ExecuteUpdate();

                    // Remove record from records table (lookup table)
                    session.CreateSQLQuery($"DELETE FROM {BuddyItemRecordTable.Table}")
                        .ExecuteUpdate();

                    // Replica stats
                    session.CreateSQLQuery($"DELETE FROM ReplicaItemRow WHERE replicaitemid IN (SELECT id FROM ReplicaItem2 WHERE playeritemid IS NULL AND buddyitemid IS NOT NULL)")
                        .ExecuteUpdate();

                    session.CreateSQLQuery($"DELETE FROM ReplicaItem2 WHERE playeritemid IS NULL AND buddyitemid IS NOT NULL")
                        .ExecuteUpdate();



                    transaction.Commit();
                }
            }
        }
    }
}
