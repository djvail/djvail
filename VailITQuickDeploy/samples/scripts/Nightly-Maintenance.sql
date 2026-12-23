-- Example SQL script for VailITQuickDeploy.
-- Batches are separated by GO lines (like SSMS and sqlcmd). PRINT messages and the first rows of any
-- result set are written to the run log. With StopOnError, the first failing batch stops the script.

PRINT 'Updating statistics on ' + DB_NAME() + ' as ' + SUSER_SNAME();
EXEC sp_updatestats;
GO

-- Show the five largest tables
SELECT TOP (5) s.name + '.' + t.name AS TableName, SUM(p.rows) AS [Rows]
FROM sys.tables t
JOIN sys.schemas s ON s.schema_id = t.schema_id
JOIN sys.partitions p ON p.object_id = t.object_id AND p.index_id IN (0, 1)
GROUP BY s.name, t.name
ORDER BY [Rows] DESC;
GO
