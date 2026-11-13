using System.Buffers.Binary;
using System.Text;

namespace Apriconverter.Core;

/// <summary>Checks the finalized ISO BMFF structure without loading media payloads into memory.</summary>
public static class Mp4Inspector
{
    private sealed record Box(string Type, long Payload, long End, long Start);

    public static void Validate(string path)
    {
        using var stream = File.OpenRead(path);
        var top = Boxes(stream, 0, stream.Length);
        var moov = top.SingleOrDefault(box => box.Type == "moov") ?? throw Invalid("Нет индекса moov.");
        var mdat = top.FirstOrDefault(box => box.Type == "mdat") ?? throw Invalid("Нет медиаданных mdat.");
        if (moov.Start > mdat.Start || top.Any(box => box.Type == "moof")) throw Invalid("MP4 не подготовлен для быстрого воспроизведения.");
        var movie = Boxes(stream, moov.Payload, moov.End);
        var tracks = movie.Where(box => box.Type == "trak").ToArray();
        var trackIds = new HashSet<uint>();
        foreach (var track in tracks) {
            var header = Required(Boxes(stream, track.Payload, track.End), "tkhd");
            stream.Position = header.Payload; var version = stream.ReadByte();
            var offset = version switch { 0 => 12, 1 => 20, _ => throw Invalid("Неизвестная версия заголовка дорожки.") };
            if (header.End - header.Payload < offset + 4) throw Invalid("Повреждён ID дорожки.");
            var id = Read32(stream, header.Payload + offset);
            if (id == 0 || !trackIds.Add(id)) throw Invalid("Повторяющийся или пустой ID дорожки.");
        }
        foreach (var track in tracks) {
            var references = Boxes(stream, track.Payload, track.End).FirstOrDefault(box => box.Type == "tref");
            if (references == null) continue;
            foreach (var chapter in Boxes(stream, references.Payload, references.End).Where(box => box.Type == "chap")) {
                if ((chapter.End - chapter.Payload) % 4 != 0) throw Invalid("Повреждена ссылка на главы.");
                for (var offset = chapter.Payload; offset < chapter.End; offset += 4)
                    if (!trackIds.Contains(Read32(stream, offset))) throw Invalid("Ссылка на отсутствующую дорожку глав.");
            }
        }
        CheckDuration(stream, Required(movie, "mvhd"));
        var videoTracks = 0;
        Span<byte> code = stackalloc byte[4];
        foreach (var track in movie.Where(box => box.Type == "trak"))
        {
            var mdia = Required(Boxes(stream, track.Payload, track.End), "mdia");
            var media = Boxes(stream, mdia.Payload, mdia.End);
            var handler = Required(media, "hdlr");
            if (handler.End - handler.Payload < 12) throw Invalid("Повреждён заголовок дорожки.");
            stream.Position = handler.Payload + 8;
            stream.ReadExactly(code);
            if (Encoding.ASCII.GetString(code) != "vide") continue;
            videoTracks++;
            CheckDuration(stream, Required(media, "mdhd"));
            var minf = Required(media, "minf");
            var stbl = Required(Boxes(stream, minf.Payload, minf.End), "stbl");
            var samples = Boxes(stream, stbl.Payload, stbl.End);
            var times = Required(samples, "stts");
            var chunks = Required(samples, "stsc");
            var offsets = samples.FirstOrDefault(box => box.Type is "stco" or "co64") ?? throw Invalid("Нет индекса положения кадров.");
            CheckEntryCount(stream, times, 8);
            CheckEntryCount(stream, chunks, 12);
            CheckEntryCount(stream, offsets, offsets.Type == "co64" ? 8 : 4);
            var stsz = Required(samples, "stsz");
            if (stsz.End - stsz.Payload < 12 || Read32(stream, stsz.Payload + 8) == 0) throw Invalid("Видеодорожка не содержит кадров.");
            var descriptions = Required(samples, "stsd");
            if (descriptions.End - descriptions.Payload < 8 || Read32(stream, descriptions.Payload + 4) == 0
                || Read32(stream, descriptions.Payload + 4) != Boxes(stream, descriptions.Payload + 8, descriptions.End).Count)
                throw Invalid("Повреждены описания кадров.");
            ValidateSampleTables(stream, times, chunks, offsets, stsz, Read32(stream, descriptions.Payload + 4), top.Where(box => box.Type == "mdat").ToArray());
            // Absence of stss means every sample is a sync sample; an explicitly empty stss is invalid here.
            if (samples.FirstOrDefault(box => box.Type == "stss") is { } sync) {
                var entries = CheckEntryCount(stream, sync, 4);
                var sampleCount = Read32(stream, stsz.Payload + 8);
                uint previous = 0;
                for (uint entry = 0; entry < entries; entry++) {
                    var sample = Read32(stream, sync.Payload + 8 + entry * 4L);
                    if (sample <= previous || sample > sampleCount) throw Invalid("Повреждён индекс ключевых кадров.");
                    previous = sample;
                }
            }
        }
        if (videoTracks == 0) throw Invalid("Нет видеодорожки в индексе MP4.");
    }

    private static void CheckDuration(Stream stream, Box box)
    {
        if (box.End - box.Payload < 20) throw Invalid("Поврежден заголовок длительности.");
        stream.Position = box.Payload;
        var version = stream.ReadByte();
        var offset = version switch { 0 => 12, 1 => 20, _ => throw Invalid("Неизвестная версия заголовка времени.") };
        if (box.End - box.Payload < offset + (version == 1 ? 12 : 8)) throw Invalid("Поврежден заголовок времени.");
        var timescale = Read32(stream, box.Payload + offset);
        var duration = version == 1 ? Read64(stream, box.Payload + offset + 4) : Read32(stream, box.Payload + offset + 4);
        if (timescale == 0 || duration == 0 || duration == ulong.MaxValue || (version == 0 && duration == uint.MaxValue))
            throw Invalid("Нулевая или неизвестная длительность в индексе MP4.");
    }
    private static uint CheckEntryCount(Stream stream, Box box, int stride)
    {
        if (box.End - box.Payload < 8) throw Invalid("Повреждён индекс кадров MP4.");
        var count = Read32(stream, box.Payload + 4);
        if (count == 0 || (long)count * stride > box.End - box.Payload - 8) throw Invalid("Пустой или обрезанный индекс кадров MP4.");
        return count;
    }

    private static void ValidateSampleTables(Stream stream, Box times, Box chunks, Box offsets, Box sizes, uint descriptions, Box[] media)
    {
        var sampleCount = Read32(stream, sizes.Payload + 8);
        var fixedSize = Read32(stream, sizes.Payload + 4);
        if (fixedSize == 0 && (long)sampleCount * 4 > sizes.End - sizes.Payload - 12) throw Invalid("Обрезана таблица размеров кадров.");
        ulong timedSamples = 0;
        ulong timedDuration = 0;
        var timeEntries = Read32(stream, times.Payload + 4);
        for (uint entry = 0; entry < timeEntries; entry++) {
            var count = Read32(stream, times.Payload + 8 + entry * 8L);
            var delta = Read32(stream, times.Payload + 12 + entry * 8L);
            if (count == 0) throw Invalid("Повреждена таблица времени кадров.");
            timedSamples += count;
            if (timedSamples > sampleCount) throw Invalid("Таблица времени ссылается на отсутствующие кадры.");
            timedDuration += (ulong)count * delta;
        }
        if (timedSamples != sampleCount || timedDuration == 0) throw Invalid("Число кадров или длительность не совпадают с таблицей времени.");

        var chunkCount = Read32(stream, offsets.Payload + 4);
        var mappingCount = Read32(stream, chunks.Payload + 4);
        ulong mappedSamples = 0;
        uint previousChunk = 0;
        for (uint entry = 0; entry < mappingCount; entry++) {
            var position = chunks.Payload + 8 + entry * 12L;
            var firstChunk = Read32(stream, position);
            var samplesPerChunk = Read32(stream, position + 4);
            var descriptionIndex = Read32(stream, position + 8);
            var nextChunk = entry + 1 < mappingCount ? Read32(stream, position + 12) : (ulong)chunkCount + 1;
            if (firstChunk <= previousChunk || firstChunk > chunkCount || entry == 0 && firstChunk != 1
                || nextChunk <= firstChunk || nextChunk > (ulong)chunkCount + 1 || samplesPerChunk == 0 || descriptionIndex == 0 || descriptionIndex > descriptions)
                throw Invalid("Повреждена таблица групп кадров.");
            var rangeSamples = (nextChunk - firstChunk) * samplesPerChunk;
            if (mappedSamples + rangeSamples > sampleCount) throw Invalid("Группы ссылаются на отсутствующие кадры.");
            for (ulong chunk = firstChunk; chunk < nextChunk; chunk++) {
                var offsetPosition = offsets.Payload + 8 + ((long)chunk - 1) * (offsets.Type == "co64" ? 8 : 4);
                var offset = offsets.Type == "co64" ? Read64(stream, offsetPosition) : Read32(stream, offsetPosition);
                ulong bytes = (ulong)fixedSize * samplesPerChunk;
                if (fixedSize == 0) {
                    for (uint sample = 0; sample < samplesPerChunk; sample++)
                        bytes += Read32(stream, sizes.Payload + 12 + ((long)mappedSamples + sample) * 4);
                }
                if (bytes == 0 || !media.Any(box => offset >= (ulong)box.Payload && offset < (ulong)box.End && bytes <= (ulong)box.End - offset))
                    throw Invalid("Индекс кадров выходит за границы медиаданных mdat.");
                mappedSamples += samplesPerChunk;
            }
            previousChunk = firstChunk;
        }
        if (mappedSamples != sampleCount) throw Invalid("Не все кадры присутствуют в индексе групп.");
    }
    private static Box Required(List<Box> boxes, string name) => boxes.FirstOrDefault(box => box.Type == name) ?? throw Invalid("Нет таблицы " + name + ".");
    private static List<Box> Boxes(Stream stream, long start, long end)
    {
        var result = new List<Box>();
        Span<byte> type = stackalloc byte[4];
        for (var position = start; position < end;)
        {
            if (end - position < 8) throw Invalid("Обрезанный индекс MP4.");
            var length = Read32(stream, position);
            stream.Position = position + 4;
            stream.ReadExactly(type);
            var header = length == 1 ? 16 : 8;
            if (end - position < header) throw Invalid("Обрезанный расширенный заголовок MP4.");
            ulong size = length == 1 ? Read64(stream, position + 8) : length == 0 ? (ulong)(end - position) : length;
            if (size < (ulong)header || size > (ulong)(end - position)) throw Invalid("Неверный размер блока MP4.");
            result.Add(new Box(Encoding.ASCII.GetString(type), position + header, position + (long)size, position));
            position += (long)size;
        }
        return result;
    }
    private static uint Read32(Stream stream, long position) { Span<byte> bytes = stackalloc byte[4]; stream.Position = position; stream.ReadExactly(bytes); return BinaryPrimitives.ReadUInt32BigEndian(bytes); }
    private static ulong Read64(Stream stream, long position) { Span<byte> bytes = stackalloc byte[8]; stream.Position = position; stream.ReadExactly(bytes); return BinaryPrimitives.ReadUInt64BigEndian(bytes); }
    private static InvalidOperationException Invalid(string detail) => new("Проверка видеодорожки MP4: " + detail);
}
