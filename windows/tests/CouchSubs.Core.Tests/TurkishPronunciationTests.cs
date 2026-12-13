// SPDX-License-Identifier: AGPL-3.0-only
using CouchSubs.Core.Dubbing;
namespace CouchSubs.Core.Tests;

public class TurkishPronunciationTests
{
    [Fact]
    public void MinValueNeverRecurses() =>
        Assert.StartsWith("eksi dokuz kentilyon", TurkishNumbers.Words(long.MinValue));

    [Theory]
    [InlineData("-3,05", "eksi üç virgül sıfır beş")]
    [InlineData("−%25", "eksi yüzde yirmi beş")]
    [InlineData("3-5", "üç-beş")]
    [InlineData("2,9999999999999999999999", "2,9999999999999999999999")]
    [InlineData("09:05", "dokuz sıfır beş")]
    [InlineData("%0,5", "yüzde sıfır virgül beş")]
    public void NumericMeaningIsPreserved(string value, string expected) =>
        Assert.Equal(expected, TurkishNumbers.SpellOut(value));

    [Fact]
    public void MeasuresOnlyExpandAfterNumbers() =>
        Assert.Equal("iki kilometre, üç kilogram, beş milisaniye ve M.", SpeechText.Prepare("2 km, 3 kg, 5 ms ve M."));
}
