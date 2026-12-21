using System.Text.Json;

namespace GimDvr;

public sealed partial class Store
{
    // Give previously exhausted clips one more attempt only after the upgraded detector is ready.
    public int RetryLegacyDetections()
    {
        using var db=Open();
        using var transaction=db.BeginTransaction();
        using var cmd=db.CreateCommand();
        cmd.Transaction=transaction;
        cmd.CommandText="INSERT OR IGNORE INTO settings(key,json) VALUES('motion-analysis-v2-retry','true')";
        if(cmd.ExecuteNonQuery()==0)return 0;
        cmd.CommandText="""
            UPDATE detections SET attempts=2
            WHERE state IN ('partial','error') AND attempts>=3
              AND EXISTS (SELECT 1 FROM recordings r WHERE r.id=detections.recordingId
                          AND r.duration>0 AND r.duration<=180 AND r.bytes BETWEEN 1 AND 268435456)
            """;
        var count=cmd.ExecuteNonQuery();
        transaction.Commit();
        return count;
    }
    public object DetectionQueueSnapshot()
    {
        using var db=Open();using var cmd=db.CreateCommand();
        cmd.CommandText="""
        SELECT COALESCE(d.state,'pending'),COUNT(*),COALESCE(SUM(r.duration),0),MIN(r.start),
          SUM(CASE WHEN d.state IN ('partial','error') AND d.attempts>=3 THEN 1 ELSE 0 END)
        FROM recordings r LEFT JOIN detections d ON d.recordingId=r.id GROUP BY COALESCE(d.state,'pending')
        """;
        var states=new Dictionary<string,object>();long queued=0,exhausted=0;double queuedSeconds=0;DateTimeOffset? oldest=null;
        using(var reader=cmd.ExecuteReader())while(reader.Read())
        {
            var state=reader.GetString(0);var count=reader.GetInt64(1);var seconds=reader.GetDouble(2);var failed=reader.GetInt64(4);
            states[state]=new{count,videoSeconds=Math.Round(seconds,2),exhausted=failed};exhausted+=failed;
            // All unresolved entries, including retry-exhausted failures, remain visible in backlog metrics.
            if(state!="complete"){queued+=count;queuedSeconds+=seconds;var start=DateTimeOffset.Parse(reader.GetString(3));if(oldest is null||start<oldest)oldest=start;}
        }
        return new{states,unresolvedFiles=queued,unresolvedVideoSeconds=Math.Round(queuedSeconds,2),retryExhaustedFiles=exhausted,
            oldestUnresolvedStartUtc=oldest,oldestUnresolvedAgeSeconds=oldest is null?(double?)null:Math.Round((DateTimeOffset.UtcNow-oldest.Value).TotalSeconds,1),
            configuredRecordingCameras=Cameras().Count(c=>c.Enabled&&c.RecordingEnabled)};
    }
    // Load all results for a returned page in one query, never expose filesystem paths.
    public List<Recording> WithDetection(List<Recording> recordings)
    {
        if(recordings.Count==0)return recordings;
        using var db=Open();using var cmd=db.CreateCommand();
        var keys=recordings.Select((r,i)=>{var key="$id"+i;Param(cmd,key,r.Id);return key;}).ToArray();
        cmd.CommandText=$"SELECT recordingId,state,result FROM detections WHERE recordingId IN ({string.Join(',',keys)})";
        using var reader=cmd.ExecuteReader();var results=new Dictionary<string,DetectionResult>();
        while(reader.Read())results[reader.GetString(0)]=reader.IsDBNull(2)?new(reader.GetString(1)):JsonSerializer.Deserialize<DetectionResult>(reader.GetString(2))!;
        return recordings.Select(r=>r with{Detection=results.GetValueOrDefault(r.Id)??new("pending")}).ToList();
    }
    readonly object detectionClaimGate=new();
    // The service holds the cross-process owner lock; serialize local lane claims.
    public Recording? ClaimDetection(bool oldest=false)
    {
        lock(detectionClaimGate){var recording=NextDetection(oldest);if(recording is not null)SaveDetection(recording.Id,new("processing"));return recording;}
    }
    public Recording? NextDetection(bool oldest=false)
    {
        using var db=Open();using var cmd=db.CreateCommand();
        cmd.CommandText="""
        SELECT r.* FROM detections d INDEXED BY ix_detections_state CROSS JOIN recordings r ON r.id=d.recordingId
        WHERE d.state IN ('pending','error','partial')
          AND (d.state='pending' OR (d.attempts<3 AND d.updated<$retry))
        ORDER BY r.start
        """+(oldest?" ASC":" DESC")+",r.id LIMIT 1";
        Param(cmd,"$retry",DateTimeOffset.UtcNow.AddMinutes(-5).ToString("O"));
        using var r=cmd.ExecuteReader();return r.Read()?new(r.GetString(0),r.GetString(1),r.GetString(2),r.GetString(3),DateTimeOffset.Parse(r.GetString(4)),r.GetDouble(5),r.GetInt64(6)):null;
    }
    public void ResetInterruptedDetections()
    {
        using var db=Open();using var cmd=db.CreateCommand();cmd.CommandText="UPDATE detections SET state='pending',result=NULL WHERE state='processing'";cmd.ExecuteNonQuery();
    }
    public void DeferDetection(string id)
    {
        using var db=Open();
        using var cmd=db.CreateCommand();
        cmd.CommandText="UPDATE detections SET state='pending',result=NULL,attempts=max(0,attempts-1) WHERE recordingId=$id AND state='processing'";
        Param(cmd,"$id",id);
        cmd.ExecuteNonQuery();
    }
    public void SaveDetection(string id,DetectionResult result)
    {
        using var db=Open();using var cmd=db.CreateCommand();
        cmd.CommandText="""
        INSERT INTO detections(recordingId,state,result,attempts,updated)
        SELECT $id,$state,$result,CASE WHEN $state='processing' THEN 1 ELSE 0 END,$now WHERE EXISTS(SELECT 1 FROM recordings WHERE id=$id)
        ON CONFLICT(recordingId) DO UPDATE SET state=$state,result=$result,updated=$now,attempts=detections.attempts+CASE WHEN $state='processing' THEN 1 ELSE 0 END
        """;
        Param(cmd,"$id",id);Param(cmd,"$state",result.State);Param(cmd,"$result",JsonSerializer.Serialize(result));Param(cmd,"$now",DateTimeOffset.UtcNow.ToString("O"));cmd.ExecuteNonQuery();
    }
}
