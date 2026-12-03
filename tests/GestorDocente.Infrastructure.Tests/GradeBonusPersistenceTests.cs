using GestorDocente.Application;
using GestorDocente.Domain;
using GestorDocente.Infrastructure;
using Xunit;

namespace GestorDocente.Infrastructure.Tests;

public sealed class GradeBonusPersistenceTests
{
    [Fact]
    public async Task Individual_and_group_assignments_survive_reopening_and_backup_and_respect_lock_and_deletion()
    {
        var folder=Path.Combine(Path.GetTempPath(),"signa-bonus-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var path=Path.Combine(folder,"profile.db");
            var catalog=new CatalogService(new SqliteCatalogStore(path));
            var period=catalog.CreateSemester(2026,2);
            var course=catalog.CreateCourse(period.Id,"BON","Bonificación ficticia","Pruebas","01");
            var service=catalog.Open(course.Id);
            await service.AddStudentAsync("Ana ficticia");await service.AddStudentAsync("Bruno ficticio");
            var ana=service.Current.Students[0].Id;var bruno=service.Current.Students[1].Id;
            service.ConfigureGroups(1,[new(){Id="p",Name="Parcial",Weight=100}]);
            await service.SetGradeAsync(1,ana,"p",4.75m);await service.SetGradeAsync(1,bruno,"p",2m);
            var original=service.Cut(1).Grades.ToArray();
            await service.SaveGradeBonusesAsync(1,"p",true,[new(ana,0.5m)],service.Current);
            Assert.Equal(5m,GradeCalculator.Cut(service.Cut(1),ana));
            Assert.Equal(2m,GradeCalculator.Cut(service.Cut(1),bruno));
            await service.SaveGradeBonusesAsync(1,"p",true,[new(ana,0.25m),new(bruno,0.25m)],service.Current);
            await service.SaveGradeBonusesAsync(1,"p",false,[new(ana,0.25m),new(bruno,0.25m)],service.Current);
            Assert.Equal(2m,GradeCalculator.Cut(service.Cut(1),bruno));
            await service.SaveGradeBonusesAsync(1,"p",true,[new(bruno,0.25m)],service.Current);
            service=catalog.Open(course.Id);
            Assert.Equal(original,service.Cut(1).Grades);
            Assert.Equal(0.675m,GradeCalculator.Final(service.Current,bruno));
            Assert.Equal(4.75m,GradeCalculator.Cut(service.Cut(1),ana));
            await Assert.ThrowsAsync<AcademicValidationException>(()=>service.SaveGradeBonusesAsync(1,"p",true,[new(ana,5.01m)],service.Current));
            var previous=service.Current;
            await service.SetCutLockedAsync(1,true);
            await Assert.ThrowsAsync<AcademicValidationException>(()=>service.SaveGradeBonusesAsync(1,"p",true,[],previous));
            await Assert.ThrowsAsync<AcademicValidationException>(()=>service.SaveGradeBonusesAsync(1,"p",true,[],service.Current));

            service.ConfigureGroups(2,[new(){Id="q",Name="Quices",Weight=100,Mode=EvaluationMode.SubActivities,
                Activities=[new(){Id="q1",Name="Quiz 1"},new(){Id="q2",Name="Quiz 2"}]}]);
            await service.SetGradeAsync(2,ana,"q1",4.75m);
            await service.SetGradeAsync(2,ana,"q2",2m);
            await service.SaveGradeBonusesAsync(2,"q1",true,[new(ana,0.375m),new(bruno,0.375m)],service.Current);
            await service.SaveGradeBonusesAsync(2,"q",true,[new(ana,0.25m)],service.Current);
            await service.SetCutLockedAsync(2,true);
            await Assert.ThrowsAsync<AcademicValidationException>(()=>service.SaveGradeBonusesAsync(2,"q1",false,[],service.Current));

            var archive=Path.Combine(folder,"copia.aulabk");
            new LocalBackupService(path,()=>false).Create(archive);
            var restored=Path.Combine(folder,"restored.db");
            _=new SqliteCatalogStore(restored);
            new LocalBackupService(restored,()=>false).Restore(archive);
            var reopened=new CatalogService(new SqliteCatalogStore(restored)).Open(course.Id);
            Assert.Equal(2.25m,GradeCalculator.Cut(reopened.Cut(1),bruno));
            Assert.True(reopened.Cut(1).IsLocked);
            var restoredCut=reopened.Cut(2);
            var index=new AcademicCutReadIndex(restoredCut);
            Assert.True(restoredCut.IsLocked);
            Assert.Equal(4.75m,index.Grade(ana,"q1"));
            Assert.Equal(5m,index.ActivityResult(ana,"q1").Final);
            Assert.Null(index.ActivityResult(bruno,"q1").Final);
            Assert.Equal(3.75m,index.Cut(ana));
            Assert.Equal(0.375m,restoredCut.Bonuses.Single(bonus=>bonus.TargetId=="q1").Entries.Single(entry=>entry.StudentId==bruno).Points);
        }
        finally{Directory.Delete(folder,true);}
    }
}
