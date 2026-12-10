USE [SMS]
GO
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO

CREATE OR ALTER PROCEDURE [dbo].[pr_AuditLog_DeleteAll]
	@pUserID VARCHAR(50) = 'SYSTEM'
AS
BEGIN
	SET NOCOUNT ON;

	DECLARE @ErrorMessage NVARCHAR(4000), @ErrorSeverity INT, @ErrorState INT, @AuditMessage VARCHAR(4000);
	DECLARE @FunctionName VARCHAR(50) = 'pr_AuditLog_DeleteAll';
	DECLARE @RowsAffected INT;

	BEGIN TRY
		DELETE FROM [dbo].[tbls_AuditLog];
		SET @RowsAffected = @@ROWCOUNT;
		SELECT @RowsAffected AS [RowsAffected];
	END TRY
	BEGIN CATCH
		SELECT @ErrorMessage = ERROR_MESSAGE(),
			   @ErrorSeverity = ERROR_SEVERITY(),
			   @ErrorState = ERROR_STATE();

		SET @AuditMessage = 'Error purging system audit log: ' + @ErrorMessage;
		EXEC [dbo].[sp_AddAuditLogEntry]
			@pUserID = @pUserID,
			@pMessageType = 'SMS_CRUD',
			@pSeverity = 'Error',
			@pModule = 'SMS_SystemAudit',
			@pFunction = @FunctionName,
			@pDescription = @AuditMessage;

		RAISERROR(@ErrorMessage, @ErrorSeverity, @ErrorState);
	END CATCH
END;
GO
