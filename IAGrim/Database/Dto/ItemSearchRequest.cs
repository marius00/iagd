using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using IAGrim.Services.ItemStats;

namespace IAGrim.Database.Dto {

    public class ItemSearchRequest {
        public string? Wildcard { get; set; }
        public List<string[]> Filters { get; set; } = new List<string[]>();

        /// <summary>
        /// Per-checkbox numeric stat filters (e.g. Fire damage &gt;= 30) attached via each stat checkbox's
        /// filter button. Each is applied as an in-database subquery against the pre-computed stat table.
        /// Empty/null for searches with no numeric stat filters.
        /// </summary>
        public List<StatValueFilter> StatValueFilters { get; set; } = new List<StatValueFilter>();

        public float MinimumLevel { get; set; }
        public float MaximumLevel { get; set; }
        public string? Rarity { get; set; }
        public string[]? Slot { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether the search should exclude items with types specified in the <see cref="Slot"/> array.
        /// If <see langword="true"/>, items with types in <see cref="Slot"/> will be excluded.
        /// If <see langword="false"/>, items with types in <see cref="Slot"/> will be included.
        /// </summary>
        public bool SlotInverse { get; set; }

        /// <summary>
        /// Pet-bonus scope: restrict all other stat filters to the item's pet records instead of its
        /// player-facing records (e.g. "attack speed on the pet"). See PlayerItemDaoImpl.
        /// </summary>
        public bool PetBonuses { get; set; }

        /// <summary>
        /// Plain "has a pet bonus" filter (the legacy behaviour): match items that grant any pet bonus,
        /// without scoping the other stat filters to the pet. Combines with normal filters so a player
        /// can search e.g. "has a pet bonus AND cold damage (on the player)".
        /// </summary>
        public bool HasPetBonus { get; set; }

        /// <summary>
        /// Only items with an ascendant affix (AscendantAffixNameRecord / AscendantAffix2hNameRecord).
        /// </summary>
        public bool HasAscendant { get; set; }
        public bool IsRetaliation { get; set; }
        public bool DuplicatesOnly { get; set; }
        public string? Mod { get; set; }
        public bool IsHardcore { get; set; }
        public bool RecipeItemsOnly { get; set; }
        public int PrefixRarity { get; set; }

        public List<string> Classes { get; set; } = new List<string>();

        public bool SocketedOnly { get; set; }

        public bool RecentOnly { get; set; }

        /// <summary>
        /// Items which grants a skill that can be placed on the hotbar and triggered.
        /// </summary>
        public bool WithGrantSkillsOnly { get; set; }

        public bool WithSummonerSkillOnly { get; set; }

        public bool IsEmpty {
            get {
                if (!String.IsNullOrEmpty(Wildcard))
                    return false;
                if (Filters.Count > 0)
                    return false;
                if (MinimumLevel >= 1 || MaximumLevel <= 84)
                    return false;
                if (!String.IsNullOrEmpty(Rarity) || Slot != null)
                    return false;
                if (PetBonuses || HasPetBonus || IsRetaliation || Classes.Count > 0 || SocketedOnly || RecentOnly || HasAscendant)
                    return false;
                if (WithGrantSkillsOnly || WithSummonerSkillOnly || DuplicatesOnly || PrefixRarity > 0)
                    return false;
                if (StatValueFilters?.Count > 0)
                    return false;
                return true;
            }
        }
    }
}
