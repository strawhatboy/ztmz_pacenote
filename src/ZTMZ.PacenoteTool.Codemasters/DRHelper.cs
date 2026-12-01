using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Base.Game;

namespace ZTMZ.PacenoteTool.Codemasters
{
    public class ItineraryProperty
    {
        public float start_z { set; get; }
        public string track_name { set; get; } = "";
    }

    public class CarNameAndShiftRPMPercentage
    {
        public string car_name { set; get; } = "";
        public float shift_rpm_percentage { set; get; } = 0.0f;
        public string car_class { set; get; } = "";
    }

    [JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Metadata)]
    [JsonSerializable(typeof(Dictionary<string, List<ItineraryProperty>>), TypeInfoPropertyName = "Tracks")]
    [JsonSerializable(typeof(Dictionary<string, CarNameAndShiftRPMPercentage>), TypeInfoPropertyName = "Cars")]
    [JsonSerializable(typeof(Dictionary<string, string[]>), TypeInfoPropertyName = "CarCodes")]
    [JsonSerializable(typeof(Dictionary<string, string>), TypeInfoPropertyName = "RouteNames")]
    internal partial class DirtLookupJsonContext : JsonSerializerContext { }

    public class DRHelper
    {
        // not lazy, initialized when loading the assembly
        private static DRHelper _instance = new DRHelper();
        public static DRHelper Instance => _instance;
        public Dictionary<string, List<ItineraryProperty>> ItineraryMap_DR1 { set; get; } = new();
        
        public Dictionary<string, List<ItineraryProperty>> ItineraryMap_DR2 { set; get; } = new();

        public Dictionary<string, CarNameAndShiftRPMPercentage> CarMap_DR1 { set; get; } = new();
        public Dictionary<string, CarNameAndShiftRPMPercentage> CarMap_DR2 { set; get; } = new();
        public Dictionary<string, string[]> CarCodes_DR2 { get; }
        public IReadOnlyDictionary<string, string> RouteNames_DR2 { get; }
        private DRHelper()
        {
            var json = DirtLookupJsonContext.Default;
            ItineraryMap_DR1 = ReadLookup("track_dict_dr1.json", json.Tracks);
            ItineraryMap_DR2 = ReadLookup("track_dict_dr2.json", json.Tracks);
            CarMap_DR1 = ReadLookup("car_dict_dr1.json", json.Cars);
            CarMap_DR2 = ReadLookup("car_dict_dr2.json", json.Cars);
            CarCodes_DR2 = ReadLookup("car_codes_dr2.json", json.CarCodes);
            RouteNames_DR2 = ReadLookup("route_names_dr2.json", json.RouteNames);
        }

        private static T ReadLookup<T>(string name, JsonTypeInfo<T> typeInfo) where T : class =>
            JsonSerializer.Deserialize(StringHelper.ReadContentFromResource(typeof(DRHelper).Assembly, name), typeInfo)
            ?? throw new JsonException($"Empty DiRT lookup table: {name}");

        public string GetCarName(IGame game, float idleRPM, float maxRPM, float maxGears) {
            Dictionary<string, CarNameAndShiftRPMPercentage> carMap;
            if (game is DirtRally) 
            {
                carMap = this.CarMap_DR1;
            } else if (game is DirtRally2) {
                carMap = this.CarMap_DR2;
            } else {
                return "UnknownCar";
            }
            return GetCarName(carMap, idleRPM, maxRPM, maxGears);
        }

        public string GetCarName(Dictionary<string, CarNameAndShiftRPMPercentage> carMap, float idleRPM, float maxRPM, float maxGears) {
            var key = $"{(maxRPM/10).ToString("f2", CultureInfo.InvariantCulture)}_{(idleRPM/10).ToString("f2", CultureInfo.InvariantCulture)}_{maxGears.ToString("f2", CultureInfo.InvariantCulture)}";
            if (carMap.ContainsKey(key))
            {
                return carMap[key].car_name;
            }
            return "UnknownCar";
        }

        public float GetCarShiftPercentage(IGame game, float idleRPM, float maxRPM, float maxGears) {
            Dictionary<string, CarNameAndShiftRPMPercentage> carMap;
            if (game is DirtRally) 
            {
                carMap = this.CarMap_DR1;
            } else if (game is DirtRally2) {
                carMap = this.CarMap_DR2;
            } else {
                return 0.9f;
            }
            return GetCarShiftPercentage(carMap, idleRPM, maxRPM, maxGears);
        }

        public float GetCarShiftPercentage(Dictionary<string, CarNameAndShiftRPMPercentage> carMap, float idleRPM, float maxRPM, float maxGears) {
            var key = $"{(maxRPM/10).ToString("f2", CultureInfo.InvariantCulture)}_{(idleRPM/10).ToString("f2", CultureInfo.InvariantCulture)}_{maxGears.ToString("f2", CultureInfo.InvariantCulture)}";
            if (carMap.ContainsKey(key))
            {
                return carMap[key].shift_rpm_percentage;
            }
            return 0.9f;
        }

        public string GetCarClass(IGame game, float idleRPM, float maxRPM, float maxGears) {
            Dictionary<string, CarNameAndShiftRPMPercentage> carMap;
            if (game is DirtRally) 
            {
                carMap = this.CarMap_DR1;
            } else if (game is DirtRally2) {
                carMap = this.CarMap_DR2;
            } else {
                return "UnknownCarClass";
            }
            return GetCarClass(carMap, idleRPM, maxRPM, maxGears);
        }

        public string GetCarClass(Dictionary<string, CarNameAndShiftRPMPercentage> carMap, float idleRPM, float maxRPM, float maxGears) {
            var key = $"{(maxRPM/10).ToString("f2", CultureInfo.InvariantCulture)}_{(idleRPM/10).ToString("f2", CultureInfo.InvariantCulture)}_{maxGears.ToString("f2", CultureInfo.InvariantCulture)}";
            if (carMap.ContainsKey(key))
            {
                return carMap[key].car_class;
            }
            return "UnknownCarClass";
        }

        public string GetItinerary(IGame game, string trackLength, float startZ)
        {
            Dictionary<string, List<ItineraryProperty>> itineraryMap;
            if (game is DirtRally) 
            {
                itineraryMap = this.ItineraryMap_DR1;
            } else if (game is DirtRally2) {
                itineraryMap = this.ItineraryMap_DR2;
            } else {
                return "UnknownTrack";
            }
            return GetItinerary(itineraryMap, trackLength, startZ);
        }

        public string GetItinerary(Dictionary<string, List<ItineraryProperty>> itineraryMap, string trackLength, float startZ) {
            if (itineraryMap.ContainsKey(trackLength))
            {
                var candidates = itineraryMap[trackLength];
                float min = float.MaxValue;
                int minIndex = 0;
                for (int i = 0; i < candidates.Count; i++)
                {
                    var item = candidates[i];
                    var diff = Math.Abs(item.start_z - startZ);
                    if (diff < min)
                    {
                        min = diff;
                        minIndex = i;
                    }
                }

                return candidates[minIndex].track_name.Replace(',', '_');
            }
            return "UnknownTrack";
        }
    }
}
