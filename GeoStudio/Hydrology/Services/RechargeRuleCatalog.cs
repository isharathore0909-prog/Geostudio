using System.Collections.Generic;
using GeoStudio.Hydrology.Models;

namespace GeoStudio.Hydrology.Services
{
    /// <summary>
    /// Authoritative catalog of Artificial Recharge siting rules (Sheet1: QUERIES)
    /// and Annexure-1 GIS output representations & attribute schemas (Sheet2 / Annexure-1 images).
    /// Blank cells in the source sheets are forward-filled from the preceding row.
    /// </summary>
    public static class RechargeRuleCatalog
    {
        private static RechargeRepresentationSpec PointSpec(string label = "Point") => new()
        {
            GeometryKind = RechargeGeometryKind.Point,
            SymbolLabel = label
        };

        private static RechargeRepresentationSpec LineAndPointSpec(double maxSpacingM, string label) => new()
        {
            GeometryKind = RechargeGeometryKind.LineAndPoint,
            SymbolLabel = label,
            MaxPointSpacingMeters = maxSpacingM
        };

        private static RechargeRepresentationSpec PolygonAndPointSpec(string label = "Polygon 01-05 Ha & 01 Point Per Polygon") => new()
        {
            GeometryKind = RechargeGeometryKind.PolygonAndPoint,
            SymbolLabel = label,
            MinPolygonAreaHa = 1.0,
            MaxPolygonAreaHa = 5.0
        };

        private static RechargeRepresentationSpec AreaCappedPointSpec(double maxHa = 5.0, string label = "01 Point Max. 05 Ha.") => new()
        {
            GeometryKind = RechargeGeometryKind.AreaCappedPoint,
            SymbolLabel = label,
            MaxAreaPerPointHa = maxHa
        };

        public static IReadOnlyList<RechargeRuleEntry> GetAllRules() => _rules;

        private static readonly List<RechargeRuleEntry> _rules = new()
        {
            new RechargeRuleEntry
            {
                SNo = 30, Category = "Arable", SubCategory = "Water Harvesting", ActivityName = "Khadin", ShortName = "",
                Representation = PointSpec(),
                Attributes = new AnnexureAttributeSpec { RequireLatitude = true, RequireLongitude = true, RequireCatchmentArea = true, RequireElevationDifference = true, RequireRunOff = true, RequireLengthOfFlow = true, RequireFetchLength = true, SubmergenceAreaRule = "Y", StorageCapacityRule = "Y", StructureLengthRule = "Y", WidthRule = "UAV", HeightOrDepthRule = "2", RequireFarmerName = true, RequireKhasaraNo = true },
                AllowedLandCategories = new[] { "Arable" }, MaxSlopePercent = 2.0,
                SitingSummary = "Arable land, up to 2% slope, length > 200 m, multiple farmer holdings."
            },
            new RechargeRuleEntry
            {
                SNo = 13, Category = "Arable", SubCategory = "Water Harvesting", ActivityName = "Water Harvesting Structure", ShortName = "WHS",
                Representation = PointSpec(),
                Attributes = new AnnexureAttributeSpec { RequireLatitude = true, RequireLongitude = true, RequireCatchmentArea = true, RequireElevationDifference = true, RequireRunOff = true, RequireLengthOfFlow = true, RequireFetchLength = true, SubmergenceAreaRule = "Y", StorageCapacityRule = "Y", StructureLengthRule = "Y", WidthRule = "UAV", HeightOrDepthRule = "2", RequireFarmerName = true, RequireKhasaraNo = true },
                AllowedLandCategories = new[] { "Arable", "Non Arable" }, AllowedStreamOrders = new[] { 2, 3 },
                SitingSummary = "2nd and 3rd order drain."
            },
            new RechargeRuleEntry
            {
                SNo = 18, Category = "DLT", SubCategory = "Conservation-DLT", ActivityName = "Dry Stone Masonry Pond", ShortName = "DSMP",
                Representation = PointSpec(),
                Attributes = new AnnexureAttributeSpec { RequireLatitude = true, RequireLongitude = true, RequireCatchmentArea = true, RequireElevationDifference = true, RequireRunOff = true, RequireLengthOfFlow = true, RequireFetchLength = true, SubmergenceAreaRule = "Y", StorageCapacityRule = "Y", StructureLengthRule = "Y", WidthRule = "UAV", HeightOrDepthRule = "Y", RequireKhasaraNo = true },
                AllowedLandCategories = new[] { "DLT", "Non Arable" }, AllowedStreamOrders = new[] { 1, 2 }, MaxSlopePercent = 6.0, MaxCatchmentHa = 20.0,
                SitingSummary = "1st/2nd order stream in hilly area, catchment <= 20 Ha (<=5 Ha in 1st, 10-20 Ha in 2nd), slope <= 6%, max 100 m length, 3 m height."
            },
            new RechargeRuleEntry
            {
                SNo = 16, Category = "DLT", SubCategory = "WHS", ActivityName = "Anicut", ShortName = "PCD",
                Representation = PointSpec(),
                Attributes = new AnnexureAttributeSpec { RequireLatitude = true, RequireLongitude = true, RequireCatchmentArea = true, RequireElevationDifference = true, RequireRunOff = true, RequireLengthOfFlow = true, RequireFetchLength = true, SubmergenceAreaRule = "Y", StorageCapacityRule = "Y", StructureLengthRule = "Y", WidthRule = "UAV", HeightOrDepthRule = "1.5", RequireKhasaraNo = true },
                AllowedLandCategories = new[] { "DLT" }, AllowedStreamOrders = new[] { 4, 5, 6, 7 }, MinSlopePercent = 2.0, MaxSlopePercent = 3.0, MinCatchmentHa = 100.0,
                SitingSummary = "Narrow point in main stream 4th order and above, catchment > 100 Ha, no existing structure within 50 m U/S & D/S, no turn, slope 2-3%, rocky foundation, good seasonal rainfall."
            },
            new RechargeRuleEntry
            {
                SNo = 17, Category = "DLT", SubCategory = "WHS", ActivityName = "Micro Storage Tank", ShortName = "MST",
                Representation = PointSpec(),
                Attributes = new AnnexureAttributeSpec { RequireLatitude = true, RequireLongitude = true, RequireCatchmentArea = true, RequireElevationDifference = true, RequireRunOff = true, RequireLengthOfFlow = true, RequireFetchLength = true, SubmergenceAreaRule = "Y", StorageCapacityRule = "Y", StructureLengthRule = "Y", WidthRule = "UAV", HeightOrDepthRule = "3.40-16", RequireKhasaraNo = true },
                AllowedLandCategories = new[] { "DLT", "Non Arable", "Forest" }, AllowedStreamOrders = new[] { 2, 3 }, MinCatchmentHa = 500.0,
                SitingSummary = "Non-arable/Forest, 2nd and 3rd order drain, catchment >= 500 Ha."
            },
            new RechargeRuleEntry
            {
                Category = "DLT", SubCategory = "WHS", ActivityName = "Minor Irrigation Tank", ShortName = "MIT",
                Representation = PointSpec(),
                Attributes = new AnnexureAttributeSpec { RequireLatitude = true, RequireLongitude = true, RequireCatchmentArea = true, RequireElevationDifference = true, RequireRunOff = true, RequireLengthOfFlow = true, RequireFetchLength = true, SubmergenceAreaRule = "Y", StorageCapacityRule = "Y", StructureLengthRule = "Y", WidthRule = "UAV", HeightOrDepthRule = "3.40-16", RequireKhasaraNo = true },
                AllowedLandCategories = new[] { "DLT" },
                SitingSummary = "DLT WHS Minor Irrigation Tank."
            },
            new RechargeRuleEntry
            {
                SNo = 15, Category = "DLT", SubCategory = "WHS", ActivityName = "Pakka Checkdam", ShortName = "PCD",
                Representation = PointSpec(),
                Attributes = new AnnexureAttributeSpec { RequireLatitude = true, RequireLongitude = true, RequireCatchmentArea = true, RequireElevationDifference = true, RequireRunOff = true, RequireLengthOfFlow = true, RequireFetchLength = true, SubmergenceAreaRule = "Y", StorageCapacityRule = "Y", StructureLengthRule = "Y", WidthRule = "UAV", HeightOrDepthRule = "1", RequireKhasaraNo = true },
                AllowedLandCategories = new[] { "DLT" }, AllowedStreamOrders = new[] { 3, 4 }, MinSlopePercent = 2.0, MaxSlopePercent = 3.0, MaxCatchmentHa = 100.0,
                SitingSummary = "Narrow 3rd/4th order stream, catchment <= 100 Ha, no turn, no existing structure within 50 m U/S & D/S, slope 2-3%, preferably ~1000 mm rainfall."
            },
            new RechargeRuleEntry
            {
                SNo = 5, Category = "DLT", SubCategory = "WHS", ActivityName = "Percolation Tank", ShortName = "PT",
                Representation = PointSpec(),
                Attributes = new AnnexureAttributeSpec { RequireLatitude = true, RequireLongitude = true, RequireCatchmentArea = true, RequireElevationDifference = true, RequireRunOff = true, RequireLengthOfFlow = true, RequireFetchLength = true, SubmergenceAreaRule = "Y", StorageCapacityRule = "Y", StructureLengthRule = "Y", WidthRule = "UAV", HeightOrDepthRule = "3", RequireKhasaraNo = true },
                AllowedLandCategories = new[] { "DLT", "Non Arable" }, MaxSlopePercent = 6.0, MinCatchmentHa = 20.0,
                SitingSummary = "Non-arable/DLT, any stream order, catchment > 20 Ha, slope <= 6%."
            },
            new RechargeRuleEntry
            {
                SNo = 7, Category = "Non Arable", SubCategory = "Water Harvesting", ActivityName = "Earthen Checkdam (ECD)", ShortName = "ECD",
                Representation = PointSpec(),
                Attributes = new AnnexureAttributeSpec { RequireLatitude = true, RequireLongitude = true, RequireCatchmentArea = true, RequireElevationDifference = true, RequireRunOff = true, RequireLengthOfFlow = true, RequireFetchLength = true, SubmergenceAreaRule = "Y", StorageCapacityRule = "Y", StructureLengthRule = "Y", WidthRule = "UAV", HeightOrDepthRule = "1.5", RequireKhasaraNo = true },
                AllowedLandCategories = new[] { "Non Arable", "Arable" },
                SitingSummary = "Valley portion, construct in series, length up to 30 m."
            },
            new RechargeRuleEntry
            {
                SNo = 26, Category = "Non Arable", SubCategory = "Water Harvesting", ActivityName = "Johad", ShortName = "",
                Representation = PointSpec(),
                Attributes = new AnnexureAttributeSpec { RequireLatitude = true, RequireLongitude = true, RequireCatchmentArea = true, RequireElevationDifference = true, RequireRunOff = true, RequireLengthOfFlow = true, RequireFetchLength = true, SubmergenceAreaRule = "Y", StorageCapacityRule = "Y", StructureLengthRule = "Y", WidthRule = "UAV", HeightOrDepthRule = "Y", RequireKhasaraNo = true },
                AllowedLandCategories = new[] { "Non Arable" }, MaxSlopePercent = 3.0,
                SitingSummary = "Non-arable plain area / natural depression with gentle slope up to 3% (Nadi: W. Rajasthan, Johad: NE infiltration, Talai: SE depression)."
            },
            new RechargeRuleEntry
            {
                SNo = 4, Category = "Non Arable", SubCategory = "Water Harvesting", ActivityName = "Mini Percolation Tank", ShortName = "MPT",
                Representation = PointSpec(),
                Attributes = new AnnexureAttributeSpec { RequireLatitude = true, RequireLongitude = true, RequireCatchmentArea = true, RequireElevationDifference = true, RequireRunOff = true, RequireLengthOfFlow = true, RequireFetchLength = true, SubmergenceAreaRule = "Y", StorageCapacityRule = "Y", StructureLengthRule = "Y", WidthRule = "UAV", HeightOrDepthRule = "3", RequireKhasaraNo = true },
                AllowedLandCategories = new[] { "Non Arable" }, AllowedStreamOrders = new[] { 1, 2 }, MaxSlopePercent = 6.0, MaxCatchmentHa = 20.0,
                SitingSummary = "1st/2nd order stream, <= 5 Ha in 1st order or 10-20 Ha in 2nd order, slope <= 6%, max 100 m length, 3 m height."
            },
            new RechargeRuleEntry
            {
                SNo = 21, Category = "Non Arable", SubCategory = "Water Harvesting", ActivityName = "Nadi/WHS Deepening/De-Silting", ShortName = "",
                Representation = PointSpec(),
                Attributes = new AnnexureAttributeSpec { RequireLatitude = true, RequireLongitude = true, RequireCatchmentArea = true, RequireElevationDifference = true, RequireRunOff = true, RequireLengthOfFlow = true, RequireFetchLength = true, SubmergenceAreaRule = "Y", StorageCapacityRule = "Y", StructureLengthRule = "Y", WidthRule = "UAV", HeightOrDepthRule = "2", RequireKhasaraNo = true },
                AllowedLandCategories = new[] { "Existing Water Body", "Non Arable" },
                SitingSummary = "Existing water body, fetch length > 50 m, gap area with lower WHS density."
            },
            new RechargeRuleEntry
            {
                SNo = 12, Category = "Non Arable", SubCategory = "Conservation", ActivityName = "Sunken Pond", ShortName = "",
                Representation = PointSpec(),
                Attributes = new AnnexureAttributeSpec { RequireLatitude = true, RequireLongitude = true, RequireCatchmentArea = true, RequireElevationDifference = true, RequireRunOff = true, RequireLengthOfFlow = true, RequireFetchLength = true, StructureLengthRule = "20", WidthRule = "20", HeightOrDepthRule = "4", RequireKhasaraNo = true },
                AllowedLandCategories = new[] { "Non Arable" }, MaxSlopePercent = 3.0, MinCatchmentHa = 2.0,
                SitingSummary = "Non-arable land, min 2 Ha catchment, up to 3% slope, where drainage banks are not available."
            },
            new RechargeRuleEntry
            {
                SNo = 11, Category = "Arable", SubCategory = "Water Harvesting", ActivityName = "Farm Pond / Khet Talai", ShortName = "FP",
                Representation = PointSpec(),
                Attributes = new AnnexureAttributeSpec { RequireLatitude = true, RequireLongitude = true, RequireCatchmentArea = true, SubmergenceAreaRule = "400", StorageCapacityRule = "1200", StructureLengthRule = "20", WidthRule = "20", HeightOrDepthRule = "3", RequireFarmerName = true, RequireKhasaraNo = true },
                AllowedLandCategories = new[] { "Arable" }, MaxSlopePercent = 3.0,
                SitingSummary = "Arable land (farmer's field), up to 3% slope."
            },
            new RechargeRuleEntry
            {
                SNo = 8, Category = "Arable", SubCategory = "Moisture Conservation", ActivityName = "Field Bunding", ShortName = "FB",
                Representation = LineAndPointSpec(500.0, "Line & 01 Point for Max. Per 500 Mtr"),
                Attributes = new AnnexureAttributeSpec { RequireLatitude = true, RequireLongitude = true, StructureLengthRule = "Y", RequireFarmerName = true, RequireKhasaraNo = true },
                AllowedLandCategories = new[] { "Arable" }, MaxSlopePercent = 6.0,
                SitingSummary = "Arable land (farmer's field), up to 6% slope, 120 RM/ha."
            },
            new RechargeRuleEntry
            {
                SNo = 9, Category = "Arable", SubCategory = "Moisture Conservation", ActivityName = "Peripheral Bund", ShortName = "PB",
                Representation = LineAndPointSpec(600.0, "Line & 01 Point for Max. Per 600 Mtr"),
                Attributes = new AnnexureAttributeSpec { RequireLatitude = true, RequireLongitude = true, StructureLengthRule = "Y", RequireFarmerName = true, RequireKhasaraNo = true },
                AllowedLandCategories = new[] { "Arable" },
                SitingSummary = "Arable land adjoining rivers/drains/ravines."
            },
            new RechargeRuleEntry
            {
                SNo = 10, Category = "Arable", SubCategory = "Moisture Conservation", ActivityName = "PRT", ShortName = "PRT",
                // Blank Symbol in Sheet2/Image1 -> forward-filled from Peripheral Bund above
                Representation = LineAndPointSpec(600.0, "Line & 01 Point for Max. Per 600 Mtr"),
                Attributes = new AnnexureAttributeSpec { RequireLatitude = true, RequireLongitude = true, StructureLengthRule = "Y", RequireFarmerName = true, RequireKhasaraNo = true },
                AllowedLandCategories = new[] { "Arable" }, MinSlopePercent = 1.0, MaxSlopePercent = 3.0,
                SitingSummary = "Hilly areas of arable land (farmer's field), 1-3% slope, 100 RM/ha."
            },
            new RechargeRuleEntry
            {
                SNo = 22, Category = "DLT", SubCategory = "Conservation-DLT", ActivityName = "Bank Stabilisation", ShortName = "",
                Representation = LineAndPointSpec(600.0, "Line & 01 Point for Max. Per 600 Mtr"),
                Attributes = new AnnexureAttributeSpec { RequireLatitude = true, RequireLongitude = true, StructureLengthRule = "Y", RequireKhasaraNo = true },
                AllowedLandCategories = new[] { "DLT", "Existing Water Body" },
                SitingSummary = "Existing water body / drain where fetch length > 50 m, nala width increases/shortens abruptly, erodable soil & high flow accumulation."
            },
            new RechargeRuleEntry
            {
                SNo = 20, Category = "DLT", SubCategory = "Conservation-DLT", ActivityName = "Sub Surface Barrier", ShortName = "",
                Representation = PointSpec(),
                Attributes = new AnnexureAttributeSpec { RequireLatitude = true, RequireLongitude = true, StructureLengthRule = "Y", RequireKhasaraNo = true },
                AllowedLandCategories = new[] { "DLT" }, MinSlopePercent = 0.0, MaxSlopePercent = 2.0,
                SitingSummary = "In drain where silt is deposited, slope 0-2%, shallow unconfined aquifer (depth <= 10 m bgl, thickness > 5 m)."
            },
            new RechargeRuleEntry
            {
                SNo = 2, Category = "Non Arable", SubCategory = "Conservation", ActivityName = "Contour Continuous Trench (CCT)", ShortName = "CCT",
                Representation = PolygonAndPointSpec(),
                Attributes = new AnnexureAttributeSpec { RequireLatitude = true, RequireLongitude = true, StructureLengthRule = "Y", RequireKhasaraNo = true },
                AllowedLandCategories = new[] { "Non Arable" }, MaxSlopePercent = 6.0,
                SitingSummary = "Non-arable land below SGT, up to 6% slope, 600 RM/ha, 1 activity up to 5 Ha."
            },
            new RechargeRuleEntry
            {
                SNo = 3, Category = "Non Arable", SubCategory = "Conservation", ActivityName = "Deep CCT", ShortName = "DCCT",
                Representation = LineAndPointSpec(1100.0, "Line & 01 Point for Max. Per 1100 Mtr"),
                Attributes = new AnnexureAttributeSpec { RequireLatitude = true, RequireLongitude = true, StructureLengthRule = "Y", RequireKhasaraNo = true },
                AllowedLandCategories = new[] { "Non Arable", "Arable", "Junction" }, MinSlopePercent = 0.0, MaxSlopePercent = 3.0, ExcludeRockyStrata = true,
                SitingSummary = "Junction of arable and non-arable land / foothill, 0-3% slope, 400 RM/ha, avoid rocky terrain."
            },
            new RechargeRuleEntry
            {
                SNo = 1, Category = "Non Arable", SubCategory = "Conservation", ActivityName = "Staggered Trench", ShortName = "SGT",
                Representation = PolygonAndPointSpec(),
                Attributes = new AnnexureAttributeSpec { RequireLatitude = true, RequireLongitude = true, StructureLengthRule = "Y", RequireKhasaraNo = true },
                AllowedLandCategories = new[] { "Non Arable", "Forest" }, MinSlopePercent = 6.0, MaxSlopePercent = 20.0, ExcludeRockyStrata = true,
                SitingSummary = "Non-arable / Forest / Govt. land, hilly terrain, 6-20% slope, 500 RM/ha, 1 activity up to 5 Ha, avoid rocky strata."
            },
            new RechargeRuleEntry
            {
                Category = "Arable", SubCategory = "Moisture Conservation", ActivityName = "Gully Plugs", ShortName = "",
                Representation = PointSpec(),
                Attributes = new AnnexureAttributeSpec { RequireLatitude = true, RequireLongitude = true, RequireFarmerName = true, RequireKhasaraNo = true },
                AllowedLandCategories = new[] { "Arable" },
                SitingSummary = "Arable moisture conservation gully plugs."
            },
            new RechargeRuleEntry
            {
                Category = "Arable", SubCategory = "Moisture Conservation", ActivityName = "Field Outlet (Waste Weir)", ShortName = "",
                // Forward-filled from Deep CCT above
                Representation = LineAndPointSpec(1100.0, "Line & 01 Point for Max. Per 1100 Mtr"),
                Attributes = new AnnexureAttributeSpec { RequireLatitude = true, RequireLongitude = true, RequireKhasaraNo = true },
                AllowedLandCategories = new[] { "Arable" },
                SitingSummary = "Arable moisture conservation field outlet (waste weir)."
            },
            new RechargeRuleEntry
            {
                SNo = 14, Category = "DLT", SubCategory = "Conservation-DLT", ActivityName = "Gabion Structure", ShortName = "",
                Representation = PointSpec(),
                Attributes = new AnnexureAttributeSpec { RequireLatitude = true, RequireLongitude = true, RequireKhasaraNo = true },
                AllowedLandCategories = new[] { "DLT" }, AllowedStreamOrders = new[] { 1, 2 }, MinSlopePercent = 2.0, MaxSlopePercent = 5.0, MinCatchmentHa = 20.0, MaxCatchmentHa = 50.0,
                SitingSummary = "1st or 2nd order stream, catchment ~20-50 Ha, slope 2-5%."
            },
            new RechargeRuleEntry
            {
                SNo = 19, Category = "DLT", SubCategory = "Conservation-DLT", ActivityName = "Recharging Shaft Aquifer", ShortName = "",
                Representation = PointSpec(),
                Attributes = new AnnexureAttributeSpec { RequireLatitude = true, RequireLongitude = true, RequireKhasaraNo = true },
                AllowedLandCategories = new[] { "DLT", "Other Department" },
                SitingSummary = "Near hand pump and bore well; alluvial sand/gravel, sandstone, or weathered/fractured hard-rock aquifer."
            },
            new RechargeRuleEntry
            {
                Category = "DLT", SubCategory = "Conservation-DLT", ActivityName = "Sunken Gully Pit", ShortName = "",
                // Forward-filled from Recharging Shaft Aquifer above
                Representation = PointSpec(),
                Attributes = new AnnexureAttributeSpec { RequireLatitude = true, RequireLongitude = true, RequireKhasaraNo = true },
                AllowedLandCategories = new[] { "DLT" },
                SitingSummary = "DLT conservation sunken gully pit."
            },
            new RechargeRuleEntry
            {
                SNo = 23, Category = "Non Arable", SubCategory = "Production Activity", ActivityName = "Afforestation", ShortName = "",
                Representation = AreaCappedPointSpec(5.0, "01 Point Max. 05 Ha."),
                Attributes = new AnnexureAttributeSpec { RequireLatitude = true, RequireLongitude = true, RequireKhasaraNo = true },
                AllowedLandCategories = new[] { "Non Arable", "Forest" }, MinCatchmentHa = 5.0,
                SitingSummary = "Forest land / non-arable with scrub, min 5 Ha."
            },
            new RechargeRuleEntry
            {
                SNo = 24, Category = "Non Arable", SubCategory = "Production Activity", ActivityName = "Pasture Development", ShortName = "",
                // Authoritative Annexure-1 Image 2: 01 Point Max. 05 Ha.
                Representation = AreaCappedPointSpec(5.0, "01 Point Max. 05 Ha."),
                Attributes = new AnnexureAttributeSpec { RequireLatitude = true, RequireLongitude = true, RequireKhasaraNo = true },
                AllowedLandCategories = new[] { "Non Arable", "Pasture" }, MinCatchmentHa = 5.0,
                SitingSummary = "Pasture land / Govt. land, min 5 Ha, in every village."
            },
            new RechargeRuleEntry
            {
                SNo = 25, Category = "Other Department", SubCategory = "Other", ActivityName = "Piezometer", ShortName = "",
                Representation = PointSpec(),
                Attributes = new AnnexureAttributeSpec { RequireLatitude = true, RequireLongitude = true, RequireKhasaraNo = true },
                AllowedLandCategories = new[] { "Other Department" },
                SitingSummary = "Downstream of MIT / PT."
            },
            new RechargeRuleEntry
            {
                SNo = 29, Category = "Other Department", SubCategory = "Other", ActivityName = "Open Well", ShortName = "",
                Representation = PointSpec(),
                Attributes = new AnnexureAttributeSpec { RequireLatitude = true, RequireLongitude = true, RequireKhasaraNo = true },
                AllowedLandCategories = new[] { "Other Department" },
                SitingSummary = "Near habitation downstream of proposed WHS/Anicut/MPT/PT/Talab."
            },
            new RechargeRuleEntry
            {
                SNo = 28, Category = "DLT", SubCategory = "Conservation-DLT", ActivityName = "LSCD", ShortName = "LSCD",
                Representation = PointSpec(),
                Attributes = new AnnexureAttributeSpec { RequireLatitude = true, RequireLongitude = true, RequireElevationDifference = true, RequireKhasaraNo = true },
                AllowedLandCategories = new[] { "DLT", "Non Arable" }, AllowedStreamOrders = new[] { 1, 2 }, MinSlopePercent = 6.0,
                SitingSummary = "Valley portion of 1st/2nd order drains, > 6% slope, surface stone available; count = elevation difference * 0.75."
            }
        };
    }
}
